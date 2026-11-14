using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

// This exercises an offscreen GPU renderer. A capture is not a window Present.
internal static class ShaderDevelopmentGpuChecks
{
    internal static int Run(string root, string shaders, string output
#if SHADER_DEVELOPMENT_WORKER
        , string? residentWorker = null, bool compareCook = false, bool resourceCycles = false, bool cycleControls = false, bool prepareControls = false
#endif
        )
    {
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new ShaderDevelopmentGpuReport();
        try { Exercise(Path.GetFullPath(root), Path.GetFullPath(shaders), output, report
#if SHADER_DEVELOPMENT_WORKER
            ,residentWorker,compareCook,resourceCycles,cycleControls,prepareControls
#endif
            ); report.Status = "passed"; }
        catch (Exception e) { report.Failure = e.ToString(); Console.Error.WriteLine(e); }
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, ShaderDevelopmentGpuJson.Default.ShaderDevelopmentGpuReport));
        Console.WriteLine($"Shader development GPU: {report.Status}; {report.Checks.Count} checks");
        return report.Status == "passed" ? 0 : 1;
    }

    private static void Exercise(string root, string shaders, string output, ShaderDevelopmentGpuReport report
#if SHADER_DEVELOPMENT_WORKER
        ,string? residentWorker,bool compareCook,bool resourceCycles,bool cycleControls,bool prepareControls
#endif
        )
    {
        string file = Path.Combine(output, "PostModule.cs");
        string source = File.ReadAllText(Path.Combine(root, "assets/showcase/shader-development/PostModule.cs.txt"));
        File.WriteAllText(file, source);
        using var service = new ShaderDevelopmentReload(file, "PostModule", root, Path.Combine(output, "cook"), Path.Combine(output, "cache"), ShaderDevelopmentKind.Color
#if SHADER_DEVELOPMENT_WORKER
            ,residentWorker
#endif
            );
        service.Ready.GetAwaiter().GetResult();
        var first = service.RequestAsync(file).GetAwaiter().GetResult();
        Check(report, first.Prepared && first.Color is not null, "initial post prepared");
        ColorPipelinePlan Plan(PostShaderPackage package, bool gain = false, bool history = false, float historyInitial = 0)
        {
            var target = new RenderTargetCompositionBuilder();
            target.Forward("geometry", "scene", "camera");
            var builder = target.Colors;
            var values = new Dictionary<string, float[]>();
            if (gain) values.Add("gain", [0.5f]);
            var pass = builder.Shader("shaderDev", builder.SceneColor, package, values);
            if (history)
            {
                var saved = builder.History("shader-dev-history", initial: new Vector4(historyInitial));
                builder.StoreHistory(saved, pass);
            }
            return target.Compile(pass, RenderTargetProfile.WindowsLight,
                new RenderDeviceCapabilities("declared probe", "1.3", true, true, true, true, true,
                    8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false),
                [new RenderRequirement("geometry", true, ["forward-v1"])]);
        }
        var initialPlan = Plan(first.Color!);
        string passId = initialPlan.Inspect().Single(p => p.ShaderCacheKey == first.Color!.Manifest.CacheKey).Id;
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(64, 64, 64, 64);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = initialPlan };
        var scene = new RenderSceneBuilder();
        const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        scene.AddMesh(new("mesh", [new(new(-.5f,-.5f,0), Vector3.UnitZ, Vector2.Zero), new(new(.5f,-.5f,0), Vector3.UnitZ, Vector2.UnitX),
            new(new(0,.5f,0), Vector3.UnitZ, Vector2.UnitY)], [0,1,2], hash, "ShaderDev.Mesh"));
        scene.AddMaterial(new("material", Vector4.One, 0, .4f, [255,255,255,255], hash, "ShaderDev.Material"));
        scene.AddCamera("camera", ForwardCamera.Patch); scene.AddInstance("one", "mesh", "material", Matrix4x4.Identity, 1u);
        string stateHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("{}")));
        var frame = scene.BuildFrame(new("shader-dev", hash, "{}", stateHash, hash, 0, 1, 1), "camera");
        using var host = new RenderThreadHost();
        using var renderer = host.CreateRendererAsync(new RenderThreadRendererDescriptor(paths, settings, effects)).GetAwaiter().GetResult();
        var original = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
#if SHADER_DEVELOPMENT_WORKER
        if(compareCook)
        {
            string validationPath=Path.Combine(shaders,"finite-validation.comp.spv");
            renderer.ValidatePipelineFiniteOutputsAsync(validationPath).GetAwaiter().GetResult();
            File.WriteAllText(file,source.Replace(".5f",".8f",StringComparison.Ordinal));
            var replacement=service.RequestAsync(file).GetAwaiter().GetResult();
            Check(report,replacement.Prepared&&replacement.Color is not null,"replacement post prepared for Cook comparison");
            var applied=service.ApplyColorBackgroundAsync(replacement,renderer,Plan(replacement.Color!),passId,validationPath).GetAwaiter().GetResult();
            Check(report,applied.Applied,"replacement post applied for Cook comparison");
            var replaced=renderer.CaptureCompositionAsync(frame,"scene").GetAwaiter().GetResult();
            using var normalCook=new ShaderDevelopmentCooker(root,Path.Combine(output,"standard-cook"));
            var standard=normalCook.Cook(replacement.Color!.Program,RenderShaderKind.Color).Package;
            var standardEffects=effects with{ColorPipeline=Plan(standard)};
            using var standardRenderer=host.CreateRendererAsync(new RenderThreadRendererDescriptor(paths,settings,standardEffects)).GetAwaiter().GetResult();
            var normal=standardRenderer.CaptureCompositionAsync(frame,"scene").GetAwaiter().GetResult();
            string iterationHash=Convert.ToHexStringLower(SHA256.HashData(replaced.ColorRgba));
            string standardHash=Convert.ToHexStringLower(SHA256.HashData(normal.ColorRgba));
            File.WriteAllText(Path.Combine(output,"cook-image-comparison.txt"),$"iterationRgbaSha256={iterationHash}\nstandardRgbaSha256={standardHash}\nbytes={replaced.ColorRgba.Length}\n");
            Check(report,replaced.ColorRgba.AsSpan().SequenceEqual(normal.ColorRgba),"replaced iteration and standard Cook produce identical GPU RGBA");
            return;
        }
#endif
        string validator = Path.Combine(shaders, "finite-validation.comp.spv");
        renderer.ValidatePipelineFiniteOutputsAsync(validator).GetAwaiter().GetResult();
        File.WriteAllText(file, source.Replace(".5f", ".8f", StringComparison.Ordinal));
        var changed = service.RequestAsync(file).GetAwaiter().GetResult();
        Check(report, changed.Prepared && changed.Color is not null, "changed post prepared");
#if SHADER_DEVELOPMENT_WORKER
        if (residentWorker is not null)
        {
            var historyEffects = effects with { ColorPipeline = Plan(first.Color!, history: true) };
            using var historyRenderer = host.CreateRendererAsync(new RenderThreadRendererDescriptor(paths, settings, historyEffects)).GetAwaiter().GetResult();
            historyRenderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
            historyRenderer.ValidatePipelineFiniteOutputsAsync(validator).GetAwaiter().GetResult();
            var historyBefore = historyRenderer.InspectColorHistoryAsync().GetAwaiter().GetResult();
            var pixelsBefore = historyRenderer.ReadColorHistoryAsync("shader-dev-history").GetAwaiter().GetResult();
            var historyPlan = Plan(changed.Color!, history: true);
            var changedShape = Plan(changed.Color!, history: true, historyInitial: .25f);
            var rejected = historyRenderer.TryReplaceColorShaderAsync(changedShape, validator).GetAwaiter().GetResult();
            Check(report, !rejected.Applied && rejected.Code == "COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED", "changed History declaration rejected");
            Check(report, historyBefore.SequenceEqual(historyRenderer.InspectColorHistoryAsync().GetAwaiter().GetResult())
                && pixelsBefore.AsSpan().SequenceEqual(historyRenderer.ReadColorHistoryAsync("shader-dev-history").GetAwaiter().GetResult()), "rejected History remains unchanged");
            var kept = service.ApplyColorBackgroundAsync(changed, historyRenderer, historyPlan, passId, validator).GetAwaiter().GetResult();
            Check(report, kept.Applied && kept.HistoryDisposition == "preserved", "unchanged History reported preserved");
            Check(report, historyBefore.SequenceEqual(historyRenderer.InspectColorHistoryAsync().GetAwaiter().GetResult())
                && pixelsBefore.AsSpan().SequenceEqual(historyRenderer.ReadColorHistoryAsync("shader-dev-history").GetAwaiter().GetResult()), "History state and pixels survive replacement");
            historyRenderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
            var historyAfterDraw = historyRenderer.InspectColorHistoryAsync().GetAwaiter().GetResult();
            Check(report, historyAfterDraw.Length == 1 && historyAfterDraw[0].Valid
                && historyAfterDraw[0].Generation == historyBefore[0].Generation
                && historyAfterDraw[0].Frames == historyBefore[0].Frames + 1,
                "next frame advances History without reset");

            string sampledFile = Path.Combine(output, "HistorySampleModule.cs");
            string sampledSource = source.Replace("return graph.Build(\"shaderDevExample\", graph.Scale(color, graph.Constant(.5f)));",
                "var uv = graph.Input<ShaderFloat2>(\"uv\");\n        var previous = graph.Sample(graph.ColorBuffer(\"previous\"), uv, graph.Constant(0f));\n        var image = graph.Sample(graph.Texture2D(\"image\"), uv, graph.Constant(0f));\n        var depth = graph.SampleDepth(graph.Depth2D(\"depth\"), uv);\n        var seed = graph.Sample(graph.StorageBuffer(\"seed\"), uv, graph.Constant(0f));\n        return graph.Build(\"shaderDevExample\", graph.Add(graph.Add(color, graph.Scale(previous, graph.Constant(.5f))), graph.Scale(image, graph.Multiply(depth, graph.Component(seed,0)))));", StringComparison.Ordinal);
            File.WriteAllText(sampledFile, sampledSource);
            using var sampledService = new ShaderDevelopmentReload(sampledFile, "PostModule", root,
                Path.Combine(output, "sample-cook"), Path.Combine(output, "sample-cache"), ShaderDevelopmentKind.Color, residentWorker);
            sampledService.Ready.GetAwaiter().GetResult();
            var sampledFirst = sampledService.RequestAsync(sampledFile).GetAwaiter().GetResult();
            Check(report, sampledFirst.Prepared && sampledFirst.Color is not null, "History-sampling shader prepared");
            using var seedCooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "seed-cook"));
            var seedGraph = new ShaderGraphBuilder();
            var seedProgram = seedGraph.Build("shaderDevReuseSeed", seedGraph.Constant(new Vector4(.1f,.2f,.3f,1)));
            var seedPackage = seedCooker.Cook(seedProgram, RenderShaderKind.Compute).Package;
            ColorPipelinePlan ShapePlan(PostShaderPackage package,int seedSize,int historySize)
            {
                var target=new RenderTargetCompositionBuilder();target.Forward("geometry","scene","camera");
                var b=target.Colors;
                var seed=b.StorageBuffer("shape-seed",new(seedSize,seedSize));b.Compute("shape-seed",seedPackage,seed);
                var historySource=b.StorageBuffer("shape-history-source",new(historySize,historySize));b.Compute("shape-history-source",seedPackage,historySource);
                var history=b.NumericHistory("shape-history",new RenderBufferExtent(historySize,historySize),new Vector4(.125f,.25f,.5f,1));
                b.StoreHistory(history,historySource);
                var color=b.Shader("shape-color",b.SceneColor,package);
                return target.Compile(color,RenderTargetProfile.WindowsLight,
                    new RenderDeviceCapabilities("declared probe","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false),
                    [new RenderRequirement("geometry",true,["forward-v1"])]);
            }
            var shapeOld=ShapePlan(first.Color!,16,16);
            var storageShape=DevelopmentColorShapeAnalysis.Inspect(shapeOld,ShapePlan(changed.Color!,32,16),64,64);
            Check(report,storageShape.PassId=="user-shape-color"&&storageShape.RecreatedBuffers.SequenceEqual(["user-buffer-shape-seed"])
                &&storageShape.ResetHistories.SequenceEqual(["shape-history"])&&storageShape.CandidateStorageBytes==20480&&storageShape.NewHistoryBytes==8192,
                "shape inventory identifies resized storage and reset History without applying");
            var historyShape=DevelopmentColorShapeAnalysis.Inspect(shapeOld,ShapePlan(changed.Color!,16,32),64,64);
            Check(report,historyShape.RecreatedBuffers.SequenceEqual(["user-buffer-shape-history-source"])
                &&historyShape.ResetHistories.SequenceEqual(["shape-history"])&&historyShape.CandidateStorageBytes==20480&&historyShape.NewHistoryBytes==32768,
                "shape inventory accounts for resized History and its source without applying");
            bool unchangedRejected=false;
            try{DevelopmentColorShapeAnalysis.Inspect(shapeOld,ShapePlan(changed.Color!,16,16),64,64);}
            catch(RenderContractException error)when(error.Code=="COLOR_SHADER_SHAPE_UNCHANGED"){unchangedRejected=true;}
            Check(report,unchangedRejected,"shape inventory rejects unchanged extent");
            using(var stagedRenderer=ForwardRenderer.CreatePipeline(paths,settings,effects with{ColorPipeline=shapeOld}))
            {
                var originalPixels=stagedRenderer.CaptureComposition(frame,"scene").ColorRgba;
                stagedRenderer.ValidatePipelineFiniteOutputs(validator);
                var oldHistory=stagedRenderer.InspectColorHistory();var oldHistoryPixels=stagedRenderer.ReadColorHistory("shape-history");
                var privateStorage=stagedRenderer.InspectPrivateColorShapeStaging(ShapePlan(changed.Color!,32,16),finiteShader:validator);
                Check(report,privateStorage.Resources.SequenceEqual(["user-buffer-shape-seed"])&&privateStorage.Histories.SequenceEqual(["shape-history"])
                    &&privateStorage.DescriptorSets>0&&privateStorage.CheckedHistoryBuffers==2&&privateStorage.ValidatedResources.Contains("user-buffer-shape-seed")&&privateStorage.Before.Live==privateStorage.After.Live
                    &&privateStorage.Before.AllocationBytes==privateStorage.After.AllocationBytes,"private storage shape staging is reclaimed");
                var privateHistory=stagedRenderer.InspectPrivateColorShapeStaging(ShapePlan(changed.Color!,16,32),finiteShader:validator);
                Check(report,privateHistory.Resources.SequenceEqual(["user-buffer-shape-history-source"])&&privateHistory.Histories.SequenceEqual(["shape-history"])
                    &&privateHistory.DescriptorSets>0&&privateHistory.CheckedHistoryBuffers==2&&privateHistory.ValidatedResources.Contains("user-buffer-shape-history-source")&&privateHistory.Before.Live==privateHistory.After.Live
                    &&privateHistory.Before.AllocationBytes==privateHistory.After.AllocationBytes,"private History shape staging is reclaimed");
                Check(report,oldHistory.SequenceEqual(stagedRenderer.InspectColorHistory())
                    &&oldHistoryPixels.AsSpan().SequenceEqual(stagedRenderer.ReadColorHistory("shape-history")),"private staging retains accepted History and handles");
                var beforeFailure=stagedRenderer.Resources();bool injectedFailure=false;
                try{stagedRenderer.InspectPrivateColorShapeStaging(ShapePlan(changed.Color!,32,16),failAfterFirstAllocation:true);}
                catch(RenderContractException error)when(error.Code=="RELOAD_PIPELINE_CREATE:InjectedShapeAllocationFailure:ErrorOutOfDeviceMemory"){injectedFailure=true;}
                var afterFailure=stagedRenderer.Resources();
                Check(report,injectedFailure&&!afterFailure.Poisoned&&beforeFailure.Live==afterFailure.Live&&beforeFailure.AllocationBytes==afterFailure.AllocationBytes
                    &&oldHistory.SequenceEqual(stagedRenderer.InspectColorHistory())&&oldHistoryPixels.AsSpan().SequenceEqual(stagedRenderer.ReadColorHistory("shape-history")),
                    "staging failure reclaims partial allocations and retains History");
                Check(report,originalPixels.AsSpan().SequenceEqual(stagedRenderer.CaptureComposition(frame,"scene").ColorRgba),"private staging retains accepted drawing");
            }
            ColorPipelinePlan SamplePlan(PostShaderPackage package)
            {
                var target = new RenderTargetCompositionBuilder(); target.Forward("geometry", "scene", "camera");
                var builder = target.Colors; var history = builder.History("sampled-history");
                var seed = builder.StorageBuffer("seed", RenderBufferExtent.Render);
                builder.Compute("seed", seedPackage, seed, RenderComputeUpdateMode.WhenInputsChange);
                var pass = builder.Shader("sampled", builder.SceneColor, package,
                    samples: new Dictionary<string,ColorSampleBinding>{{"previous",ColorSampleBinding.History(history,TextureFilter.Nearest)},
                        {"image",ColorSampleBinding.Texture(new Texture2DAsset(1,1,[64,128,192,255]))},{"depth",ColorSampleBinding.Depth()},
                        {"seed",ColorSampleBinding.Buffer(seed,TextureFilter.Nearest)}});
                var downstream = builder.Shader("sampled-suffix", pass, sampledFirst.Color!,
                    samples: new Dictionary<string,ColorSampleBinding>{{"previous",ColorSampleBinding.Color(pass,TextureFilter.Nearest)},
                        {"image",ColorSampleBinding.Texture(new Texture2DAsset(1,1,[64,128,192,255]))},{"depth",ColorSampleBinding.Depth()},
                        {"seed",ColorSampleBinding.Buffer(seed,TextureFilter.Nearest)}});
                builder.StoreHistory(history, builder.SceneColor);
                return target.Compile(downstream, RenderTargetProfile.WindowsLight,
                    new RenderDeviceCapabilities("declared probe", "1.3", true, true, true, true, true,
                        8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false),
                    [new RenderRequirement("geometry", true, ["forward-v1"])]);
            }
            var sampledPlan = SamplePlan(sampledFirst.Color!);
            string sampledId = sampledPlan.Inspect().First(p => p.ShaderCacheKey == sampledFirst.Color!.Manifest.CacheKey).Id;
            using var sampledRenderer = host.CreateRendererAsync(new RenderThreadRendererDescriptor(paths, settings, effects with { ColorPipeline = sampledPlan })).GetAwaiter().GetResult();
            sampledRenderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
            sampledRenderer.ValidatePipelineFiniteOutputsAsync(validator).GetAwaiter().GetResult();
            var sampledBefore = sampledRenderer.InspectColorHistoryAsync().GetAwaiter().GetResult();
            var sampledPixels = sampledRenderer.ReadColorHistoryAsync("sampled-history").GetAwaiter().GetResult();
            var reuseBefore = sampledRenderer.InspectComputeReuseAsync().GetAwaiter().GetResult();
            var seedBefore = sampledRenderer.ReadPipelineTensorAsync("user-buffer-seed").GetAwaiter().GetResult();
            File.WriteAllText(sampledFile, sampledSource.Replace(".5f", ".8f", StringComparison.Ordinal));
            var sampledNext = sampledService.RequestAsync(sampledFile).GetAwaiter().GetResult();
            Check(report, sampledNext.Prepared && sampledNext.Color is not null, "changed History-sampling shader prepared");
            ColorPipelinePlan SampledShapePlan(PostShaderPackage package,int seedSize,int historySize,int extraSteps=0)
            {
                var target=new RenderTargetCompositionBuilder();target.Forward("geometry","scene","camera");var b=target.Colors;
                var seed=b.StorageBuffer("sample-shape-seed",new(seedSize,seedSize));b.Compute("sample-shape-seed",seedPackage,seed);
                for(int i=0;i<extraSteps;i++)
                {
                    var extra=b.StorageBuffer("shape-limit-"+i,new(4,4));b.Compute("shape-limit-"+i,seedPackage,extra);
                }
                var sourceBuffer=b.StorageBuffer("sample-shape-history-source",new(historySize,historySize));b.Compute("sample-shape-history-source",seedPackage,sourceBuffer);
                var history=b.History("sample-shape-history",new RenderBufferExtent(historySize,historySize),ShaderSemantic.LinearColor,new Vector4(.125f,.25f,.5f,1));
                b.StoreColorHistory(history,sourceBuffer,ShaderSemantic.LinearColor);
                var color=b.Shader("sample-shape-color",b.SceneColor,package,samples:new Dictionary<string,ColorSampleBinding>
                {
                    {"previous",ColorSampleBinding.History(history,TextureFilter.Nearest)},
                    {"image",ColorSampleBinding.Texture(new Texture2DAsset(1,1,[64,128,192,255]))},
                    {"depth",ColorSampleBinding.Depth()},{"seed",ColorSampleBinding.Buffer(seed,TextureFilter.Nearest)}
                });
                return target.Compile(color,RenderTargetProfile.WindowsLight,
                    new RenderDeviceCapabilities("declared probe","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false),
                    [new RenderRequirement("geometry",true,["forward-v1"])]);
            }
            using(var sampledShapeRenderer=ForwardRenderer.CreatePipeline(paths,settings,effects with{ColorPipeline=SampledShapePlan(sampledFirst.Color!,16,16)}))
            {
                sampledShapeRenderer.CaptureComposition(frame,"scene");
                var stablePixels=sampledShapeRenderer.CaptureComposition(frame,"scene").ColorRgba;
                sampledShapeRenderer.ValidatePipelineFiniteOutputs(validator);
                var stableHistory=sampledShapeRenderer.InspectColorHistory();var stableHistoryPixels=sampledShapeRenderer.ReadColorHistory("sample-shape-history");
                var stagedSamples=sampledShapeRenderer.InspectPrivateColorShapeStaging(SampledShapePlan(sampledNext.Color!,32,16),finiteShader:validator);
                Check(report,stagedSamples.ValidatedResources.Contains("user-color-sample-shape-color")
                    &&stagedSamples.ValidatedResources.Contains("user-buffer-sample-shape-seed")&&stagedSamples.Before.Live==stagedSamples.After.Live
                    &&stagedSamples.Before.AllocationBytes==stagedSamples.After.AllocationBytes,"private replay scans changed buffer and sampled color");
                Check(report,stableHistory.SequenceEqual(sampledShapeRenderer.InspectColorHistory())
                    &&stableHistoryPixels.AsSpan().SequenceEqual(sampledShapeRenderer.ReadColorHistory("sample-shape-history")),"sampled private replay retains accepted History");
                string badFile=Path.Combine(output,"BadShapeModule.cs");
                string badSource=sampledSource.Replace("graph.Constant(.5f)","graph.Divide(graph.Constant(0f),graph.Constant(0f))",StringComparison.Ordinal);
                if(badSource==sampledSource)throw new InvalidOperationException("shape negative fixture unchanged");
                File.WriteAllText(badFile,badSource);
                using var badService=new ShaderDevelopmentReload(badFile,"PostModule",root,Path.Combine(output,"bad-shape-cook"),Path.Combine(output,"bad-shape-cache"),ShaderDevelopmentKind.Color,residentWorker);
                badService.Ready.GetAwaiter().GetResult();var badPrepared=badService.RequestAsync(badFile).GetAwaiter().GetResult();
                Check(report,badPrepared.Prepared&&badPrepared.Color is not null,"nonfinite shape candidate prepared");
                var beforeBad=sampledShapeRenderer.Resources();bool badRejected=false;
                var badResult=sampledShapeRenderer.TryReplaceColorShader(SampledShapePlan(badPrepared.Color!,32,16),validator);
                badRejected=!badResult.Applied&&badResult.Code?.StartsWith("COLOR_SHADER_REPLACEMENT_NONFINITE:",StringComparison.Ordinal)==true;
                var afterBad=sampledShapeRenderer.Resources();
                Check(report,badRejected&&!afterBad.Poisoned&&beforeBad.Live==afterBad.Live&&beforeBad.AllocationBytes==afterBad.AllocationBytes
                    &&stableHistory.SequenceEqual(sampledShapeRenderer.InspectColorHistory())
                    &&stableHistoryPixels.AsSpan().SequenceEqual(sampledShapeRenderer.ReadColorHistory("sample-shape-history")),"nonfinite shape proof reclaims staging and retains History");
                Check(report,stablePixels.AsSpan().SequenceEqual(sampledShapeRenderer.CaptureComposition(frame,"scene").ColorRgba),"sampled private replay retains accepted descriptors and drawing");
            }
            using(var limitOwner=ForwardRenderer.CreatePipeline(paths,settings,effects with{ColorPipeline=SampledShapePlan(sampledFirst.Color!,16,16,6)}))
            {
                limitOwner.CaptureComposition(frame,"scene");
                var limitPixels=limitOwner.CaptureComposition(frame,"scene").ColorRgba;
                limitOwner.ValidatePipelineFiniteOutputs(validator);
                var limitHistory=limitOwner.InspectColorHistory();var limitHistoryPixels=limitOwner.ReadColorHistory("sample-shape-history");
                var beforeLimit=limitOwner.Resources();
                var limitResult=limitOwner.TryReplaceColorShader(SampledShapePlan(sampledNext.Color!,32,16,6),validator);
                var afterLimit=limitOwner.Resources();
                Check(report,!limitResult.Applied&&limitResult.Code=="COLOR_SHADER_REPLACEMENT_DOWNSTREAM_UNSUPPORTED"
                    &&!afterLimit.Poisoned&&beforeLimit.Live==afterLimit.Live&&beforeLimit.AllocationBytes==afterLimit.AllocationBytes
                    &&limitHistory.SequenceEqual(limitOwner.InspectColorHistory())
                    &&limitHistoryPixels.AsSpan().SequenceEqual(limitOwner.ReadColorHistory("sample-shape-history")),"shape replay limit rejects without changing accepted resources or History");
                Check(report,limitPixels.AsSpan().SequenceEqual(limitOwner.CaptureComposition(frame,"scene").ColorRgba),"shape replay limit retains drawing");
            }
            foreach(var change in new[]{(Seed:32,History:16),(Seed:16,History:32)})
            {
                var oldPlan=SampledShapePlan(sampledFirst.Color!,16,16);var candidatePlan=SampledShapePlan(sampledNext.Color!,change.Seed,change.History);
                using var owner=ForwardRenderer.CreatePipeline(paths,settings,effects with{ColorPipeline=oldPlan});
                owner.CaptureComposition(frame,"scene");owner.CaptureComposition(frame,"scene");owner.ValidatePipelineFiniteOutputs(validator);
                var oldState=owner.InspectColorHistory();
                var ticket=owner.BeginBackgroundColorShader(candidatePlan,validator,"user-sample-shape-color",sampledNext.Color!.Manifest.CacheKey);
                ticket.Ready.GetAwaiter().GetResult();var installed=owner.FinishBackgroundColorShader(ticket);
                var reset=owner.InspectColorHistory();
                Check(report,installed.Applied&&installed.HistoryDisposition=="reset"&&installed.ResetHistories.SequenceEqual(["sample-shape-history"])
                    &&installed.RecreatedResources.Contains("user-history-read-sample-shape-history")&&reset.Length==1&&!reset[0].Valid&&reset[0].Frames==0
                    &&reset[0].Generation==oldState[0].Generation+1&&reset[0].ResetReason=="shape-change"
                    &&reset[0].Width==change.History&&reset[0].Height==change.History,"shape commit resets History after validation");
                var actual=owner.CaptureComposition(frame,"scene").ColorRgba;owner.ValidatePipelineFiniteOutputs(validator);
                using var coldShape=ForwardRenderer.CreatePipeline(paths,settings,effects with{ColorPipeline=candidatePlan});
                var expected=coldShape.CaptureComposition(frame,"scene").ColorRgba;
                Check(report,actual.AsSpan().SequenceEqual(expected),"shape commit first image matches cold candidate");
                coldShape.Dispose();var coldResources=coldShape.Resources();owner.Dispose();var ownerResources=owner.Resources();
                Check(report,coldResources.Live==0&&coldResources.AllocationBytes==0&&ownerResources.Live==0&&ownerResources.AllocationBytes==0,
                    "shape commit and cold renderer release all resources");
            }
            using(var threadedShape=host.CreateRendererAsync(new RenderThreadRendererDescriptor(paths,settings,effects with{ColorPipeline=SampledShapePlan(sampledFirst.Color!,16,16)})).GetAwaiter().GetResult())
            {
                threadedShape.CaptureCompositionAsync(frame,"scene").GetAwaiter().GetResult();
                threadedShape.ValidatePipelineFiniteOutputsAsync(validator).GetAwaiter().GetResult();
                var serviceCandidate=SampledShapePlan(sampledNext.Color!,32,16);
                var serviceResult=sampledService.ApplyColorBackgroundAsync(sampledNext,threadedShape,serviceCandidate,"user-sample-shape-color",validator).GetAwaiter().GetResult();
                Check(report,serviceResult.Applied&&serviceResult.HistoryDisposition=="reset"&&serviceResult.ResetHistories.SequenceEqual(["sample-shape-history"]),
                    "development service commits shape change and reports reset");
                var servicePixels=threadedShape.CaptureCompositionAsync(frame,"scene").GetAwaiter().GetResult().ColorRgba;
                using var coldService=ForwardRenderer.CreatePipeline(paths,settings,effects with{ColorPipeline=serviceCandidate});
                Check(report,servicePixels.AsSpan().SequenceEqual(coldService.CaptureComposition(frame,"scene").ColorRgba),"development service shape image matches cold candidate");
            }
            using(var cycleOwner=ForwardRenderer.CreatePipeline(paths,settings,effects with{ColorPipeline=SampledShapePlan(sampledFirst.Color!,16,16)}))
            {
                cycleOwner.CaptureComposition(frame,"scene");cycleOwner.ValidatePipelineFiniteOutputs(validator);
                var shapeCycles=new List<(int Cycle,long Live,long Bytes)>();
                for(int i=1;i<=20;i++)
                {
                    bool odd=i%2!=0;var package=odd?sampledNext.Color!:sampledFirst.Color!;
                    var cyclePlan=SampledShapePlan(package,odd?32:16,odd?16:32);
                    var cycleTicket=cycleOwner.BeginBackgroundColorShader(cyclePlan,validator,"user-sample-shape-color",package.Manifest.CacheKey);
                    cycleTicket.Ready.GetAwaiter().GetResult();var cycleResult=cycleOwner.FinishBackgroundColorShader(cycleTicket);
                    if(!cycleResult.Applied||cycleResult.HistoryDisposition!="reset")throw new InvalidOperationException("shape cycle failed: "+cycleResult.Code);
                    cycleOwner.CaptureComposition(frame,"scene");cycleOwner.ValidatePipelineFiniteOutputs(validator);
                    var memory=cycleOwner.Resources();shapeCycles.Add((i,memory.Live,memory.AllocationBytes));
                }
                File.WriteAllLines(Path.Combine(output,"shape-cycle-resources.txt"),shapeCycles.Select(s=>$"cycle={s.Cycle} live={s.Live} allocationBytes={s.Bytes}"));
                Check(report,shapeCycles.GroupBy(s=>s.Cycle%2).All(g=>g.Select(s=>(s.Live,s.Bytes)).Distinct().Count()==1),
                    "twenty alternating shape swaps retain stable GPU resources for each shape");
                cycleOwner.Dispose();var released=cycleOwner.Resources();
                Check(report,released.Live==0&&released.AllocationBytes==0,"shape cycle releases all GPU resources");
            }
            var acceptedSampled = sampledRenderer.ExportColorPipelineAsync().GetAwaiter().GetResult();
            var sampledCandidate = ColorShaderReplacement.CreateCandidate(acceptedSampled, sampledId, sampledNext.Color!);
            var sampledInspection = ColorShaderReplacement.Compare(acceptedSampled, sampledCandidate);
            Check(report, sampledInspection.Compatible && sampledInspection.PassId==sampledId
                && sampledInspection.CandidateShaderCacheKey==sampledNext.Color!.Manifest.CacheKey, "one-shader candidate preserves the complete declaration");
            var sampledApplied = sampledService.ApplyColorBackgroundAsync(sampledNext, sampledRenderer, sampledCandidate, sampledId, validator).GetAwaiter().GetResult();
            Check(report, sampledApplied.Applied && sampledApplied.HistoryDisposition == "preserved"
                && sampledBefore.SequenceEqual(sampledRenderer.InspectColorHistoryAsync().GetAwaiter().GetResult())
                && sampledPixels.AsSpan().SequenceEqual(sampledRenderer.ReadColorHistoryAsync("sampled-history").GetAwaiter().GetResult()), "History-sampling replay keeps accepted state");
            var reuseAtCommit = sampledRenderer.InspectComputeReuseAsync().GetAwaiter().GetResult();
            Check(report, reuseBefore.Length==1 && reuseAtCommit.Length==1
                && reuseBefore[0] == (reuseAtCommit[0] with { ProducerPasses=reuseBefore[0].ProducerPasses, Outputs=reuseBefore[0].Outputs })
                && reuseBefore[0].ProducerPasses.SequenceEqual(reuseAtCommit[0].ProducerPasses)
                && (reuseBefore[0].Outputs??[]).SequenceEqual(reuseAtCommit[0].Outputs??[]), "compute reuse state survives replacement");
            using var control = host.CreateRendererAsync(new RenderThreadRendererDescriptor(paths, settings, effects with { ColorPipeline = SamplePlan(sampledNext.Color!) })).GetAwaiter().GetResult();
            control.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
            var expectedSampled = control.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
            var actualSampled = sampledRenderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
            var reuseAfter = sampledRenderer.InspectComputeReuseAsync().GetAwaiter().GetResult();
            Check(report, reuseBefore.Length==1 && reuseAfter.Length==1 && reuseAfter[0].Valid
                && reuseAfter[0].Generation==reuseBefore[0].Generation && reuseAfter[0].Executions==reuseBefore[0].Executions
                && reuseAfter[0].Reuses==reuseBefore[0].Reuses+1
                && seedBefore.AsSpan().SequenceEqual(sampledRenderer.ReadPipelineTensorAsync("user-buffer-seed").GetAwaiter().GetResult()), "next frame reuses completed compute result and storage pixels");
            Check(report, sampledApplied.ReplayedPasses.Contains("user-sampled-suffix")
                && actualSampled.ColorRgba.AsSpan().SequenceEqual(expectedSampled.ColorRgba), "History, texture and depth sampling with authored suffix matches independent candidate drawing");
        }
#endif
        var plan = Plan(changed.Color!);
        var result =
#if SHADER_DEVELOPMENT_WORKER
            residentWorker is not null ? service.ApplyColorBackgroundAsync(changed, renderer, plan, passId, validator).GetAwaiter().GetResult() :
#endif
            service.ApplyColorAsync(changed, renderer, plan, passId, validator).GetAwaiter().GetResult();
        report.ApplyCode = result.Code;
        Check(report, result.Supported && result.Applied, "GPU candidate validated and applied");
        var after = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
        Check(report, !original.ColorRgba.AsSpan().SequenceEqual(after.ColorRgba), "edited shader changes offscreen image");
#if SHADER_DEVELOPMENT_WORKER
        if (residentWorker is not null)
        {
            File.WriteAllText(file, source.Replace(".5f", ".7f", StringComparison.Ordinal));
            var next = service.RequestAsync(file).GetAwaiter().GetResult();
            Check(report, next.Prepared && next.Color is not null, "second background shader prepared");
            var staged = renderer.BeginBackgroundColorShaderAsync(Plan(next.Color!), validator, passId, next.Color!.Manifest.CacheKey).GetAwaiter().GetResult();
            var during = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
            Check(report, after.ColorRgba.AsSpan().SequenceEqual(during.ColorRgba), "old shader draws while candidate is outstanding");
            System.Threading.Tasks.Task.WhenAny(staged.Ready).GetAwaiter().GetResult();
            var applied = renderer.FinishBackgroundColorShaderAsync(staged).GetAwaiter().GetResult();
            Check(report, applied.Applied, "second background pipeline applied");
            after = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
        }
#endif
        File.WriteAllText(file, source + "\ninvalid C#");
        var invalid = service.RequestAsync(file).GetAwaiter().GetResult();
        Check(report, !invalid.Prepared && invalid.Diagnostics.Any(d => d.File == file && d.Line > 0), "C# error reports file and line");
        var retained = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
        Check(report, after.ColorRgba.AsSpan().SequenceEqual(retained.ColorRgba), "failed candidate retains image");
        File.WriteAllText(file, source.Replace("\"color\"", "\"unsupportedInput\"", StringComparison.Ordinal));
        var shaderError = service.RequestAsync(file).GetAwaiter().GetResult();
        Check(report, !shaderError.Prepared && shaderError.Diagnostics.Any(d => d.File == file), "invalid shader reports file");
        retained = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
        Check(report, after.ColorRgba.AsSpan().SequenceEqual(retained.ColorRgba), "shader error retains image");
        File.WriteAllText(file, source.Replace("graph.Constant(.5f)", "graph.Uniform<ShaderFloat>(\"gain\")", StringComparison.Ordinal));
        var bindingChange = service.RequestAsync(file).GetAwaiter().GetResult();
        Check(report, bindingChange.Prepared && bindingChange.Color is not null, "changed binding prepared privately");
#if SHADER_DEVELOPMENT_WORKER
        if (residentWorker is not null)
        {
            try { service.ApplyColorBackgroundAsync(bindingChange, renderer, Plan(bindingChange.Color!, gain: true), passId, validator).GetAwaiter().GetResult(); throw new InvalidOperationException("binding change accepted"); }
            catch (ShaderDevelopmentRejectedException error)
            {
                report.BindingCode = error.Diagnostic.Code;
                Check(report, error.Diagnostic.Code == "COLOR_SHADER_REPLACEMENT_PARAMETER_CONTRACT_CHANGED"
                    && error.Diagnostic.File == file && error.Diagnostic.Line > 0, "changed binding rejected with source location");
            }
        }
        else
#endif
        {
            var rejected = service.ApplyColorAsync(bindingChange, renderer, Plan(bindingChange.Color!, gain: true), passId, validator).GetAwaiter().GetResult();
            report.BindingCode = rejected.Code;
            Check(report, !rejected.Applied && rejected.Code == "COLOR_SHADER_REPLACEMENT_PARAMETER_CONTRACT_CHANGED", "changed binding rejected");
        }
        retained = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
        Check(report, after.ColorRgba.AsSpan().SequenceEqual(retained.ColorRgba), "binding rejection retains image");
#if SHADER_DEVELOPMENT_WORKER
        // The dedicated background-path probe stops before the separate 20-swap exercise.
        if (residentWorker is not null)
        {
            if (prepareControls)
            {
                var controls=new ShaderDevelopmentFixedCycle[40];
                string directFile=Path.Combine(output,"DirectModule.cs");
                string alternateDirect=source.Replace(".5f",".8f",StringComparison.Ordinal);
                File.WriteAllText(file,source);File.WriteAllText(directFile,source);
                using var direct=new RenderLiveCompiler([directFile],"PostModule",typeof(IShaderDevelopmentModule));
                for(int i=0;i<20;i++)
                {
                    var prepared=service.RequestAsync(file).GetAwaiter().GetResult();
                    if(!prepared.Prepared)throw new InvalidOperationException("unchanged preparation failed");
                    GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
                    var resources=renderer.ResourcesAsync().GetAwaiter().GetResult();
                    controls[i]=new(i+1,resources.Live,resources.AllocationBytes,GC.GetTotalMemory(true),prepared.RetiredContext?.IsAlive??false){Phase="same-source-service"};
                }
                for(int i=0;i<20;i++)
                {
                    File.WriteAllText(directFile,i%2==0?source:alternateDirect);
                    var compiled=direct.Compile("control-"+i);
                    if(!compiled.Succeeded||compiled.Candidate is null)throw new InvalidOperationException("direct compilation failed");
                    var retired=compiled.Candidate.LoadContextWeakReference;compiled.Candidate.Dispose();
                    GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
                    var resources=renderer.ResourcesAsync().GetAwaiter().GetResult();
                    controls[20+i]=new(i+1,resources.Live,resources.AllocationBytes,GC.GetTotalMemory(true),retired.IsAlive){Phase="direct-compiler"};
                }
                report.FixedCycles=controls;
                Check(report,controls.All(s=>!s.LiveContext),"prepare control contexts unloaded");
                return;
            }
            if (cycleControls)
            {
                var controls = new ShaderDevelopmentFixedCycle[40];
                string alternateControl = source.Replace(".5f", ".8f", StringComparison.Ordinal);
                for (int i=0;i<20;i++)
                {
                    File.WriteAllText(file,i%2==0?source:alternateControl);
                    var prepared=service.RequestAsync(file).GetAwaiter().GetResult();
                    if(!prepared.Prepared)throw new InvalidOperationException("control preparation failed: "+(i+1));
                    GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
                    var resources=renderer.ResourcesAsync().GetAwaiter().GetResult();
                    controls[i]=new(i+1,resources.Live,resources.AllocationBytes,GC.GetTotalMemory(true),prepared.RetiredContext?.IsAlive??false){Phase="prepare-only"};
                }
                for (int i=0;i<20;i++)
                {
                    _=renderer.CaptureCompositionAsync(frame,"scene").GetAwaiter().GetResult();
                    GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
                    var resources=renderer.ResourcesAsync().GetAwaiter().GetResult();
                    controls[20+i]=new(i+1,resources.Live,resources.AllocationBytes,GC.GetTotalMemory(true),false){Phase="capture-only"};
                }
                report.FixedCycles=controls;
                Check(report,controls.Take(20).All(s=>!s.LiveContext),"control contexts unloaded");
                return;
            }
            if (!resourceCycles) return;
            // Allocate the entire probe ledger before sampling. Do not retain per-cycle checks,
            // weak references, captures, strings, or result objects in a growing list.
            var samples = new ShaderDevelopmentFixedCycle[20];
            string alternate = source.Replace(".5f", ".8f", StringComparison.Ordinal);
            for (int i = 0; i < samples.Length; i++)
            {
                File.WriteAllText(file, i % 2 == 0 ? source : alternate);
                var prepared = service.RequestAsync(file).GetAwaiter().GetResult();
                if (!prepared.Prepared || prepared.Color is null) throw new InvalidOperationException("cycle preparation failed: " + (i + 1));
                var swapped = service.ApplyColorBackgroundAsync(prepared, renderer, Plan(prepared.Color), passId, validator).GetAwaiter().GetResult();
                if (!swapped.Applied) throw new InvalidOperationException("cycle swap failed: " + (i + 1));
                _ = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                var resources = renderer.ResourcesAsync().GetAwaiter().GetResult();
                int submissions=renderer.ShaderDevelopmentSubmissionCountAsync().GetAwaiter().GetResult();
                samples[i] = new(i + 1, resources.Live, resources.AllocationBytes, GC.GetTotalMemory(true), prepared.RetiredContext?.IsAlive ?? false){SubmissionCount=submissions};
            }
            report.FixedCycles = samples;
            Check(report, samples.All(s => s.Live == samples[0].Live && s.AllocationBytes == samples[0].AllocationBytes), "all cycle GPU totals equal");
            Check(report, samples.All(s => !s.LiveContext), "all cycle contexts unloaded");
            return;
        }
#endif
        var retiredContexts = new List<WeakReference>();
        for (int i = 0; i < 20; i++)
        {
            string text = i % 2 == 0 ? source : source.Replace(".5f", ".8f", StringComparison.Ordinal);
            File.WriteAllText(file, text);
            var prepared = service.RequestAsync(file).GetAwaiter().GetResult();
            Check(report, prepared.Prepared && prepared.Color is not null, "cycle prepared " + (i + 1));
            if (prepared.RetiredContext is not null) retiredContexts.Add(prepared.RetiredContext);
            var swapped = service.ApplyColorAsync(prepared, renderer, Plan(prepared.Color!), passId, validator).GetAwaiter().GetResult();
            Check(report, swapped.Applied, "cycle applied " + (i + 1));
            _ = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            var resources = renderer.ResourcesAsync().GetAwaiter().GetResult();
            report.Cycles.Add(new(i + 1, resources.Live, resources.AllocationBytes, GC.GetTotalMemory(true),
                retiredContexts.Count(c => c.IsAlive)));
        }
        Check(report, report.Cycles[^1].Live == report.Cycles[0].Live
            && report.Cycles[^1].AllocationBytes == report.Cycles[0].AllocationBytes, "GPU resource totals return to initial cycle values");
        Check(report, report.Cycles[^1].LiveContexts == 0, "all cycle contexts unload");
    }
    private static void Check(ShaderDevelopmentGpuReport report, bool ok, string name)
    { if (!ok) throw new InvalidOperationException(name); report.Checks.Add(name); }
}
internal sealed class ShaderDevelopmentGpuReport
{
    public string Status { get; set; } = "failed";
    public string? Failure { get; set; }
    public string? ApplyCode { get; set; }
    public string? BindingCode { get; set; }
    public List<string> Checks { get; set; } = [];
    public List<ShaderDevelopmentGpuCycle> Cycles { get; set; } = [];
#if SHADER_DEVELOPMENT_WORKER
    public ShaderDevelopmentFixedCycle[] FixedCycles { get; set; } = [];
#endif
}
internal sealed record ShaderDevelopmentGpuCycle(int Cycle, long Live, long AllocationBytes, long ManagedBytes, int LiveContexts);
#if SHADER_DEVELOPMENT_WORKER
internal readonly record struct ShaderDevelopmentFixedCycle(int Cycle, long Live, long AllocationBytes, long ManagedBytes, bool LiveContext)
{ public string? Phase { get; init; } public int SubmissionCount { get; init; } }
#endif
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ShaderDevelopmentGpuReport))]
internal partial class ShaderDevelopmentGpuJson : JsonSerializerContext;
