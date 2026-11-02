using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int WaterAppearanceRun(string[] args)
    {
        var values = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !values.TryAdd(args[i], args[++i])) return 2;
        if (values.Count != 3) return 2;
        string output = Path.GetFullPath(values["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        bool aot=!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;
        var report = new PipelineReport { Runtime = aot?"NativeAOT":"CoreCLR", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.BuildHash = Hash(File.ReadAllBytes(aot?Environment.ProcessPath!:Path.Combine(AppContext.BaseDirectory, "Engine.Rendering.PipelineProbe.dll")));
        try
        {
            new WaterSurfaceAppearance().Validate();
            Check("pipeline-stats-unavailable-reasons",ForwardRenderer.PipelineStatisticsUnavailable(true,false,false)=="VK_KHR_pipeline_executable_properties is unavailable"
                &&ForwardRenderer.PipelineStatisticsUnavailable(true,true,false)=="pipelineExecutableInfo feature is unavailable"
                &&ForwardRenderer.PipelineStatisticsUnavailable(false,false,false) is null,"Simulated unavailable extension and unavailable feature are distinct; disabled is unchanged.");
            Reject("water-pixel-outside-water", () => new RenderShaderBuilder(RenderShaderKind.Material).CurrentWaterPixel());
            Reject("water-appearance-invalid-budget", () => (new WaterSurfaceAppearance { RefractionRayErrorWorldUnits = float.NaN }).Validate());
            Reject("water-appearance-invalid-edge", () => (new WaterSurfaceAppearance { RefractionEdgeFadeUv = 0 }).Validate());
            using var cooker = new ShaderDevelopmentCooker(values["--engine-root"], Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker); string shaders = values["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var settings = new RenderPipelineSettings(OceanWidth, OceanHeight, OceanWidth, OceanHeight);
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var fft = WaterFft(); var scene = WaterScene(report.BuildHash, fft); var input = scene.ToForwardFrameInput();
            WaterSurfaceComposition? authored = null;
            RenderColor Compose(RenderAuthoringComposer c, bool quality, bool invalid = false, bool pixel = false, bool halfPixel = false, bool wrongPixelExtent = false)
            {
                c.Resources.UseResourceProfile(RenderResourceProfile.Extended); fft.Compose(c, "fft", "water");
                var view = c.Deferred("waterGeometry", "world", "view", WaterBaseLighting("main"),
                    guideStorage: RenderDeferredGuideStorage.GBufferImage,
                    layers: [new("background", RenderSceneSelection.Exclude(1), WaterBaseLighting("background"))]);
                var optics = new WaterSurfaceOptions { FoamStrength = 0, SignalResolution=halfPixel?WaterPassResolution.Half:WaterPassResolution.Full };
                if (!quality) return WaterSurfaceAuthoring.Build(c, view, view.Layers["background"], "water", optics).Color;
                RenderStorageBuffer? pixelBuffer=null;
                if(pixel)
                {
                    var producer=c.CreateShaderBuilder(RenderShaderKind.Compute,"pixel-fixture");var graph=producer.Graph;
                    var uv=graph.Input<ShaderFloat2>("uv");
                    var rgb=graph.Add(graph.Scale(graph.Constant(Vector3.UnitX),graph.Component(uv,0)),graph.Scale(graph.Constant(Vector3.UnitY),graph.Component(uv,1)));
                    pixelBuffer=c.Resources.StorageBuffer("pixel-fixture",wrongPixelExtent?new RenderBufferExtent(8,8):RenderBufferExtent.Render);
                    c.Compute("pixel-fixture",pixelBuffer,producer.Build("pixelFixture",graph.Compose(rgb,graph.Constant(0f))));
                }
                authored = WaterSurfaceAuthoring.BuildAuthored(c, view, view.Layers["background"], "water", new()
                {
                    Normal = (b, world, normal) => normal,
                    FoamCoverage = pixel ? (b,world,normal,foam) =>
                    {
                        var g=b.Graph;
                        var sample=b.LoadCurrentWaterPixel("pixelFixtureRead",pixelBuffer!);
                        return g.Component(sample,0);
                    } : invalid ? (b, world, normal, foam) =>
                    {
                        b.Graph.RegisterNative(new("invalidAppearance", ShaderValueType.Float, ShaderSemantic.None, [], "asfloat(2143289344)", [ShaderStage.Compute], ["float32"]));
                        return b.Graph.Call<ShaderFloat>("invalidAppearance", null);
                    } : null,
                    FoamRadiance = pixel ? (b,world,normal,foam) =>
                        b.Graph.Scale(b.Graph.Constant(Vector3.One,ShaderSemantic.LinearColor),b.Graph.Component(b.CurrentWaterPixel().Uv,0)) : null
                }, options: optics);
                return authored.Color;
            }
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                var legacy = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c, false), RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(legacy, report);
                Check("water-appearance-legacy-apply", legacy.Applied, string.Join(";", legacy.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                var candidate = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c, true), RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(candidate, report);
                Check("water-appearance-identity-includes-clear", candidate.Applied, string.Join(";", candidate.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                var active = authored!; var capture = session.Capture(input); var signal = session.ReadPipelineTensor(active.Signal.ResourceId);
                Check("water-appearance-finite-optical-signal", signal.All(float.IsFinite) && signal.Where((_, i) => i % 4 == 0).Count(v => v >= 0) > 10, "Identity normal callback accepts water plus sky/clear pixels and preserves the UV/path/coverage signal ABI.");
                var saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "water-appearance.dpv"), saved);
                using (var cold = DevelopmentPipelinePackage.Load(saved).CreateRenderer())
                {
                    try { Check("water-appearance-owned-cold-exact", cold.CaptureComposition(scene, "world").ColorRgba.SequenceEqual(capture.ColorRgba), "Authored optical shader/parameters restore without compiler or saved GPU pixels."); }
                    finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
                }
                int cooks = cooker.CookCount; long created = session.Resources().Created;
                var edited = active.WithOptions(new() { FoamStrength = 0, RefractionStrength = 0, MaximumOpticalPath = 7 });
                job.SetParameters(session, session.Revision, active.SignalPassId, edited.Signal);
                job.SetParameters(session, session.Revision, active.CompositePassId, edited.Composite);
                var editedCapture = session.Capture(input); saved = job.SaveCurrent(session); long revision = session.Revision;
                Check("water-appearance-values-without-cook", cooker.CookCount == cooks && session.Resources().Created == created, "Refraction and maximum path values update both optical passes through existing value APIs.");
                var bad = job.TryApply(session, revision, scene, "world", settings, effects, c => Compose(c, true, true), RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(bad, report);
                Check("water-appearance-nan-old-hold", !bad.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved) && session.Capture(input).ColorRgba.SequenceEqual(editedCapture.ColorRgba), "A nonfinite callback cannot be hidden by zero foam/visibility/confidence and cannot replace the accepted image/owned state: " + string.Join(";", bad.Diagnostics.Select(d => d.Code)));
                Check("water-appearance-normal-image-transfer-zero", session.Draw(input).ColorRgba.Length == 0, "Diagnostic Capture is separate from ordinary drawing.");
                var pixelCandidate=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c,true,pixel:true),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(pixelCandidate,report);
                Check("water-pixel-callback-apply",pixelCandidate.Applied,string.Join(";",pixelCandidate.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                session.Capture(input);var pixelSignal=session.ReadPipelineTensor(authored!.Signal.ResourceId);
                int verified=0;bool correct=true;
                for(int i=0;i<pixelSignal.Length/4;i++)if(pixelSignal[i*4]>=0)
                {
                    float expected=((i%OceanWidth)+.5f)/OceanWidth;
                    if(MathF.Abs(pixelSignal[i*4+3]-expected)>1e-5f)correct=false;
                    verified++;
                }
                Check("water-pixel-same-texel",correct&&verified>10,$"{verified} water pixels; nearest raw load returns producer pixel-center x.");
                var pixelSaved=job.SaveCurrent(session);long pixelRevision=session.Revision;
                var half=job.TryApply(session,pixelRevision,scene,"world",settings,effects,c=>Compose(c,true,pixel:true,halfPixel:true),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(half,report);
                Check("water-pixel-half-rejected-old-hold",!half.Applied&&session.Revision==pixelRevision&&job.SaveCurrent(session).SequenceEqual(pixelSaved)
                    &&half.Diagnostics.Any(d=>d.Code.Contains("WATER_PIXEL_FULL_EXTENT_REQUIRED",StringComparison.Ordinal)),
                    "Half Signal rejects full-render pixel access and keeps the previous candidate: "+string.Join(";",half.Diagnostics.Select(d=>d.Code)));
                var wrongExtent=job.TryApply(session,pixelRevision,scene,"world",settings,effects,c=>Compose(c,true,pixel:true,wrongPixelExtent:true),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(wrongExtent,report);
                Check("water-pixel-wrong-buffer-rejected-old-hold",!wrongExtent.Applied&&session.Revision==pixelRevision&&job.SaveCurrent(session).SequenceEqual(pixelSaved)
                    &&wrongExtent.Diagnostics.Any(d=>d.Code.Contains("WATER_PIXEL_BUFFER_EXTENT",StringComparison.Ordinal)),
                    "Non-render-sized buffer is rejected: "+string.Join(";",wrongExtent.Diagnostics.Select(d=>d.Code)));
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("water-appearance-resources-recovered", report.Teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0 && t.Created == t.Destroyed), "Candidate, cold and accepted owners recover normally.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }
}
