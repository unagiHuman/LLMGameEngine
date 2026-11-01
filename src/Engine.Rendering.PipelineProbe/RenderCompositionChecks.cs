using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int CompositionRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal); bool gpu = false,sampling=false,history=false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (args[i] == "--history") { history=true;continue; }
            if (args[i] == "--sampling") { sampling=true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildFiles = Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p => Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal).Select(p => new PipelineFile(Path.GetFileName(p), Hash(File.ReadAllBytes(p)))).ToArray();
        report.BuildHash = Hash(Encoding.UTF8.GetBytes(string.Join('\n', report.BuildFiles.Select(f => f.Path + "=" + f.Sha256))));
        try
        {
            SceneBuilderCpuChecks(); CpuChecks();
            PostShaderPackage Cook(string preset, bool color = true)
            {
                string directory = Path.Combine(output, "cook-" + preset); var saved = Console.Out;
                using var text = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
                int code;
                try { Console.SetOut(text); code = ShaderCommands.Run((color ? new[] { "color", "build" } : new[] { "build" }).Concat(new[] { "--preset", preset, "--output", directory, "--engine-root", options["--engine-root"] }).ToArray()); }
                finally { Console.SetOut(saved); }
                File.WriteAllText(Path.Combine(output, "cook-" + preset + ".json"), text.ToString(), new UTF8Encoding(false));
                Check("composition-cook-" + preset, code == 0, text.ToString()); return PostShaderPackage.Load(Path.Combine(directory, "package.json"));
            }
            var tint = Cook("tint"); var mix = Cook("mix"); var fog = Cook("fog"); var invalid = Cook("nonfinite"); var oldPost = Cook("tone", false);
            ColorPlanCpuChecks(tint, mix, fog, oldPost, output);
            PostShaderPackage? sampled=null,invalidSample=null,encodedSample=null;
            if(sampling){SamplingShaderCpuChecks();sampled=CookSampling(options["--engine-root"],output,"sampling",SamplingProgram());invalidSample=CookSampling(options["--engine-root"],output,"invalid-sampling",SamplingProgram(true));encodedSample=CookSampling(options["--engine-root"],output,"encoded-sampling",EncodedSamplingProgram());SamplingPlanCpuChecks(sampled,output);
                if(history)PortableColorFixtures(sampled,invalidSample,output);}
            // The history-only entry runs independently of the sampling regression suite.
            if(history&&!sampling&&gpu)encodedSample=CookSampling(options["--engine-root"],output,"encoded-sampling",EncodedSamplingProgram());
            PostShaderPackage? historyShader=null,invalidHistory=null;
            if(history){historyShader=CookSampling(options["--engine-root"],output,"history",HistoryProgram());invalidHistory=CookSampling(options["--engine-root"],output,"invalid-history",HistoryProgram(true));HistoryCpuChecks(historyShader,output);File.WriteAllText(Path.Combine(output,"history-failure-plan.json"),ColorPipelineJson.Write(HistoryPlan(invalidHistory)),new System.Text.UTF8Encoding(false));}
            if (gpu)
            {
                string shaders = Path.GetFullPath(options["--shaders"]);
                var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
                var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
                report.ShaderFiles = Directory.EnumerateFiles(shaders, "*.spv").Order(StringComparer.Ordinal).Select(p => new PipelineFile(Path.GetFileName(p), Hash(File.ReadAllBytes(p)))).ToArray();
                RunGpu(paths, effects, new(32, 24, 64, 48, true, 1, .3f, 1, 1, 1, true), output, "existing-default", report, true);
                ColorPlanGpuChecks(paths, effects, tint, mix, fog, invalid, oldPost, report, output);
                if(sampling)SamplingGpuChecks(paths,effects,sampled!,invalidSample!,encodedSample!,report,output);
                if(history)HistoryGpuChecks(paths,effects,historyShader!,invalidHistory!,encodedSample!,report,output);
                report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.GetType().Name + ": " + error.Message; }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n", new UTF8Encoding(false));
        Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status, output, Path.Combine(output, "report.json"), null, report.Failure), PipelineJson.Default.PipelineCommandResult));
        return report.Status == "passed" ? 0 : 1;
    }
    private static Dictionary<string, float[]> Uniform(string name, params float[] values) => new(StringComparer.Ordinal) { [name] = values };
    private static ColorPipelinePlan ExampleColorPlan(PostShaderPackage tint, PostShaderPackage mix, PostShaderPackage fog)
    {
        var b = new ColorPipelineBuilder();
        var warm = b.Shader("warm", b.SceneColor, tint, Uniform("tint", 1.2f, .8f, .6f, 1));
        var cool = b.Shader("cool", b.SceneColor, tint, Uniform("tint", .5f, .9f, 1.4f, 1));
        var merged = b.Shader("merge", warm, mix, Uniform("weight", .25f), cool);
        var fogged = b.Shader("depth-color", merged, fog, new Dictionary<string, float[]> { ["fogColor"] = [.15f, .25f, .4f, 1], ["density"] = [.6f] });
        return b.Build(b.ToneMap("encode", fogged));
    }
    private static void ColorPlanCpuChecks(PostShaderPackage tint, PostShaderPackage mix, PostShaderPackage fog, PostShaderPackage oldPost, string output)
    {
        Check("color-package-separate-abi", tint.Manifest.BindingAbi == ColorShaderAuthoring.BindingAbi && oldPost.Manifest.BindingAbi == PostShaderPackage.Abi,
            "Old HDR-to-SDR tone package and new color composition have distinct preserved ABIs.");
        foreach (var p in new[] { tint, mix, fog })
            Check("color-ir-roundtrip-" + p.PackagePath, ShaderProgram.ParseJson(p.Program.CanonicalJson).IrSha256 == p.Program.IrSha256 && ColorShaderAuthoring.Generate(p.Program).Success, "Cooked source and owned canonical IR regenerate.");
        var b = new ColorPipelineBuilder(); var source = Uniform("tint", 1, 1, 1, 1); var first = b.Shader("tint", b.SceneColor, tint, source);
        var encoded = b.ToneMap("encode", first); var held = b.Build(encoded); source["tint"][0] = 999;
        var inspected = held.Inspect(); inspected[0].Uniforms["tint"][0] = 555; inspected[0] = inspected[0] with { Input = "missing" };
        b.Fxaa("later", encoded);
        Check("color-plan-owned-snapshot", held.Inspect().Length == 2 && held.Inspect()[0].Input == "extracted" && held.Inspect()[0].Uniforms["tint"][0] == 1,
            "Caller parameters, inspect arrays and subsequent builder changes cannot mutate a built plan.");
        Reject("color-plan-foreign-handle", () => b.ToneMap("foreign", new ColorPipelineBuilder().SceneColor));
        Reject("color-plan-output-linear", () => b.Build(first));
        Reject("color-plan-double-encode", () => b.ToneMap("double", encoded));
        Reject("color-plan-fxaa-linear", () => b.Fxaa("linear-aa", first));
        Reject("color-plan-shader-space", () => b.Shader("bad-space", encoded, tint, Uniform("tint", 1, 1, 1, 1)));
        Reject("color-plan-old-abi", () => b.Shader("old", first, oldPost));
        Reject("color-plan-duplicate", () => b.ToneMap("encode", first));
        Reject("color-plan-reserved-scene-id", () => b.ToneMap("scene", first));
        Reject("color-plan-uniform-missing", () => b.Shader("missing", first, tint));
        Reject("color-plan-uniform-extra", () => b.Shader("extra", first, tint, new Dictionary<string, float[]> { ["tint"] = [1, 1, 1, 1], ["other"] = [1] }));
        Reject("color-plan-uniform-shape", () => b.Shader("shape", first, tint, Uniform("tint", 1)));
        Reject("color-plan-uniform-nan", () => b.Shader("nan", first, tint, Uniform("tint", float.NaN, 1, 1, 1)));
        Reject("color-plan-aux-missing", () => b.Shader("aux-missing", first, mix, Uniform("weight", .5f)));
        Reject("color-plan-aux-extra", () => b.Shader("aux-extra", first, tint, Uniform("tint", 1, 1, 1, 1), first));
        var many = new ColorPipelineBuilder(); var last = many.ToneMap("t0", many.SceneColor);
        for (int i = 1; i < 16; i++) last = many.Fxaa("t" + i, last);
        Check("color-plan-capacity-valid", many.Build(last).Inspect().Length == 16, "Capacity includes authored and builtin color steps.");
        Reject("color-plan-over-capacity", () => many.Fxaa("overflow", last));
        var plan = ExampleColorPlan(tint, mix, fog); string manifest = Path.Combine(output, "color-plan.json");
        File.WriteAllText(manifest, ColorPipelineJson.Write(plan), new UTF8Encoding(false));
        Check("color-plan-json-roundtrip", ColorPipelineJson.Write(ColorPipelineJson.Load(manifest)) == ColorPipelineJson.Write(plan), "Explicit edges/packages/typed uniform arrays reconstruct the same owned plan.");
        string bad = Path.Combine(output, "bad-plan.json");
        File.WriteAllText(bad, "{\"schemaVersion\":1,\"passes\":[{\"id\":\"tone\",\"kind\":\"tone\",\"input\":\"future\"}],\"output\":\"tone\"}");
        Reject("color-plan-json-undefined-reference", () => ColorPipelineJson.Load(bad));
        File.WriteAllText(bad, ColorPipelineJson.Write(plan).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 1, \"unknown\": 1"));
        Reject("color-plan-json-unknown-field", () => ColorPipelineJson.Load(bad));
        var names=new ColorPipelineBuilder();var named=names.Shader("color-x",names.SceneColor,tint,Uniform("tint",1,1,1,1));
        var namedPlan=names.Build(names.ToneMap("x-uniforms",named));
        string namedManifest=Path.Combine(output,"names-plan.json");File.WriteAllText(namedManifest,ColorPipelineJson.Write(namedPlan));
        Check("color-plan-id-roundtrip",ColorPipelineJson.Write(ColorPipelineJson.Load(namedManifest))==ColorPipelineJson.Write(namedPlan),"Legal IDs that resemble storage suffixes roundtrip without aliasing the reserved scene handle.");
        var graph = RenderGraphCompiler.Compile(new([new("d", "depth", "D32_SFLOAT", false, null), new("v", "buffer", "float32", false, null)],
            [new("raster", "raster", [new("d", "depth-write")], [], "raster", ""), new("color", "color", [new("d", "compute-sampled-read"), new("v", "compute-write")], [], "compute", "")]));
        Check("color-plan-depth-barrier", graph.Barriers.Any(v => v.ResourceId == "d" && v.NewLayout == "depth-read-only" && v.DestinationStage == "compute"), "Depth write-to-read declares the actual compute stage and depth layout.");
    }
    private static void ColorPlanGpuChecks(ForwardShaderPaths paths, RenderPipelineShaderPaths effects, PostShaderPackage tint, PostShaderPackage mix,
        PostShaderPackage fog, PostShaderPackage invalid, PostShaderPackage oldPost, PipelineReport report, string output)
    {
        var plan = ColorPipelineJson.Load(Path.Combine(output, "color-plan.json"));
        var settings = new RenderPipelineSettings(32, 24, 32, 24); var input = SceneBuilderInput(report.BuildHash) with { Ui = [] };
        var customEffects = effects with { ColorPipeline = plan };
        using (var renderer = new ForwardRenderer(paths, settings, customEffects))
        {
            report.Device = renderer.DeviceInfo;
            var diagnostic = renderer.CapturePipelineDevelopment(input); var frame = renderer.CapturePipeline(input);
            var hdr = renderer.ReadPipelineTensor("extracted"); float[] warm = new float[hdr.Length], cool = new float[hdr.Length], merged = new float[hdr.Length], depthColor = new float[hdr.Length];
            float[] warmFactor = [1.2f, .8f, .6f, 1], coolFactor = [.5f, .9f, 1.4f, 1], fogColor = [.15f, .25f, .4f, 1];
            for (int i = 0; i < hdr.Length; i++)
            {
                int channel = i % 4; warm[i] = hdr[i] * warmFactor[channel]; cool[i] = hdr[i] * coolFactor[channel];
                merged[i] = warm[i] + (cool[i] - warm[i]) * .25f;
                depthColor[i] = merged[i] + (fogColor[channel] - merged[i]) * Math.Clamp(diagnostic.Depth[i / 4] * .6f, 0, 1);
            }
            Close("composition-warm", warm, renderer.ReadPipelineTensor("user-color-warm"));
            Close("composition-cool", cool, renderer.ReadPipelineTensor("user-color-cool"));
            Close("composition-merge", merged, renderer.ReadPipelineTensor("user-color-merge"));
            Close("composition-device-depth", depthColor, renderer.ReadPipelineTensor("user-color-depth-color"));
            var expected = RenderPipelineReference.ToneColor(depthColor, 32, 24, settings);
            Close("composition-encode", expected, renderer.ReadPipelineTensor("user-color-encode"));
            var rgba = RenderPipelineReference.ToRgba8(expected, 32, 24);
            Check("composition-final", rgba.Zip(frame.ColorRgba, (a, b) => Math.Abs(a - b)).Max() <= 2 && diagnostic.ColorRgba.SequenceEqual(frame.ColorRgba), "Independent branch/merge/depth formulas plus existing frozen byte tolerance2; full diagnostics match.");
            Check("composition-scene-gpu", diagnostic.ObjectIds.Contains(101u) && diagnostic.ObjectIds.Contains(0u) && diagnostic.Depth.Any(d => d < 1), "ID-built textured scene actually rasterizes; depth includes foreground and background.");
            Check("composition-executed-barriers", frame.Graph.Barriers.Length == frame.ExecutedBarriers.Length && frame.Graph.Passes.Single(p => p.Id == "user-depth-color").Accesses.Any(a => a.ResourceId == "depth" && a.Access == "compute-sampled-read"), "Declared producer and device-depth barriers are executed.");
            var depthBarrier=frame.ExecutedBarriers.Single(v=>v.Plan.BeforePass=="user-depth-color"&&v.Plan.ResourceId=="depth");
            Check("composition-native-depth-stage",depthBarrier.DestinationStage==(uint)Silk.NET.Vulkan.PipelineStageFlags.ComputeShaderBit&&depthBarrier.DestinationAccess==(uint)Silk.NET.Vulkan.AccessFlags.ShaderReadBit,"Actual image barrier targets compute shader reads, with no top-of-pipe fallback.");
            Check("composition-provenance", frame.Graph.Passes.Single(p => p.Id == "user-merge").ShaderSha256 == mix.Manifest.BinarySha256 && frame.Graph.Passes.Single(p => p.Id == "user-warm").ShaderSha256 == tint.Manifest.BinarySha256, "Every custom pass binds its own cooked shader identity.");
            Check("composition-binding", frame.Binding == input.Binding, "GPU float output cannot mutate simulation identity/state.");
            Reject("composition-uniform-tensor-rejected",()=>renderer.ReadPipelineTensor("user-uniform-user-warm"));
            SaveCompositionCapture("composition", frame, report, output);
            var created = renderer.Resources().Created; var updated = Uniform("tint", .3f, 1.4f, .7f, 1);
            renderer.SetColorUniforms("user-warm", updated); updated["tint"][0] = 99;
            var next = renderer.CapturePipeline(input);
            Check("composition-uniform-update", renderer.Resources().Created == created && !next.ColorRgba.SequenceEqual(frame.ColorRgba) && renderer.InspectColorPipeline()[0].Uniforms["tint"][0] == .3f, "Parameter update changes GPU output without Cook, graph rebuild or new native resources; caller values owned.");
            Reject("composition-uniform-failure", () => renderer.SetColorUniforms("user-warm", Uniform("tint", float.NaN, 1, 1, 1)));
            Check("composition-uniform-failure-retains", renderer.CapturePipeline(input).ColorRgba.SequenceEqual(next.ColorRgba), "Failed update retains the valid parameter data.");
            var inspection = renderer.InspectColorPipeline(); inspection[0].Uniforms["tint"][0] = 999;
            Check("composition-runtime-inspect-owned", renderer.InspectColorPipeline()[0].Uniforms["tint"][0] == .3f, "Runtime inspect returns independent nested parameter copies.");
            renderer.Dispose(); Check("composition-dispose", renderer.Resources().Live == 0 && renderer.Resources().AllocationBytes == 0, "Custom pipelines/descriptors/depth view/uniform/output memory returned after fence."); report.Teardowns.Add(renderer.Resources());
        }
        using (var renderer = new ForwardRenderer(paths, settings with { OutputWidth = 48, OutputHeight = 40 }, customEffects))
        {
            var frame = renderer.CapturePipeline(input); var encoded = renderer.ReadPipelineTensor("user-color-encode");
            var expected = RenderPipelineReference.ToRgba8(RenderPipelineReference.Bilinear(encoded, 32, 24, 48, 40), 48, 40);
            Check("composition-scale", expected.Zip(frame.ColorRgba, (a, b) => Math.Abs(a - b)).Max() <= 2, "Color pass dispatch uses render extent; final scale uses separate output extent.");
            renderer.Dispose(); Check("composition-scale-dispose", renderer.Resources().Live == 0 && renderer.Resources().AllocationBytes == 0, "Scaled graph resources returned."); report.Teardowns.Add(renderer.Resources());
        }
        using (var session = new PipelineDevelopmentSession(paths, settings, effects))
        {
            var original = session.Capture(input); long revision = session.Revision;
            var b = new ColorPipelineBuilder(); b.Shader("bad", b.SceneColor, invalid,samples:new Dictionary<string,ColorSampleBinding>{{"invalidWitness",ColorSampleBinding.Color(b.SceneColor)}}); var bad = b.Build(b.ToneMap("encode", b.SceneColor));
            var rejected = session.TryApply(revision, settings, effects with { ColorPipeline = bad }, input);
            Check("composition-candidate-failure", !rejected.Applied && rejected.Code == "COLOR_PASS_NONFINITE_RESULT" && rejected.Revision == revision && rejected.CandidateTeardown?.Live == 0 && rejected.CandidateTeardown.AllocationBytes == 0,
                "Even a disconnected declared pass is executed and finite-checked before commit; candidate resources reclaimed. Actual="+rejected.Code+",applied="+rejected.Applied+",revision="+rejected.Revision+",live="+rejected.CandidateTeardown?.Live+",allocation="+rejected.CandidateTeardown?.AllocationBytes);
            Check("composition-candidate-retains-old", session.Capture(input).ColorRgba.SequenceEqual(original.ColorRgba), "Failed authored candidate keeps old renderer/scene/binding.");
            var accepted = session.TryApply(revision, settings, customEffects, input);
            Check("composition-candidate-apply", accepted.Applied && accepted.Revision == revision + 1 && accepted.PreviousTeardown?.Live == 0 && accepted.PreviousTeardown.AllocationBytes == 0, "Valid declared composition swaps through public Revision session.");
            var stale = session.TryApply(revision, settings, effects, input);
            Check("composition-candidate-conflict", !stale.Applied && stale.Code == "PIPELINE_REVISION_CONFLICT", "Stale editing revision cannot replace current graph.");
            session.Dispose(); Check("composition-session-dispose", session.Resources().Live == 0 && session.Resources().AllocationBytes == 0, "Current session renderer reclaimed."); report.Teardowns.Add(session.Resources());
            if (rejected.CandidateTeardown is {} failed) report.Teardowns.Add(failed); if (accepted.PreviousTeardown is {} prior) report.Teardowns.Add(prior);
        }
        Reject("composition-old-tone-port-rejects-color", () => { using var _ = new ForwardRenderer(paths, settings, effects with { AuthoredPost = tint }); });
        Reject("composition-two-authoring-modes-conflict", () => { using var _ = new ForwardRenderer(paths, settings, customEffects with { AuthoredPost = oldPost }); });
        using(var named=new ForwardRenderer(paths,settings,effects with{ColorPipeline=ColorPipelineJson.Load(Path.Combine(output,"names-plan.json"))}))
        {
            var frame=named.CapturePipeline(input);
            Check("composition-resource-namespaces",frame.ColorRgba.Length==32*24*4&&frame.Graph.Resources.Select(r=>r.Id).Distinct(StringComparer.Ordinal).Count()==frame.Graph.Resources.Length,"Similar user pass/output/uniform IDs have distinct native and Graph resource namespaces.");
            named.Dispose();Check("composition-named-dispose",named.Resources().Live==0&&named.Resources().AllocationBytes==0,"Named graph resources returned.");report.Teardowns.Add(named.Resources());
        }
    }
    private static void SaveCompositionCapture(string name, PipelineFrameCapture frame, PipelineReport report, string output,ColorHistoryState[]? history=null,RenderViewObservation? view=null)
    {
        File.WriteAllBytes(Path.Combine(output, name + ".rgba"), frame.ColorRgba); PngCapture.Write(Path.Combine(output, name + ".png"), frame.ColorRgba, frame.OutputWidth, frame.OutputHeight);
        report.Captures.Add(new(name, frame.RenderWidth, frame.RenderHeight, frame.OutputWidth, frame.OutputHeight, Hash(frame.ColorRgba), frame.Settings,
            frame.Binding, frame.Graph, frame.PassTimings, frame.ExecutedBarriers, frame.GpuTimestamps, frame.Resources){History=history??[],View=view});
    }
}
