using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static RenderDeviceCapabilities TargetDeclaredCapabilities(IEnumerable<string>? implementations=null,string depthFormat="D32_SFLOAT")=>new(
        "declared fixture", "1.3", true, true, true, true, true, 8, 128u*1024*1024, 1024, 256,
        depthFormat, false, implementations);

    private static RenderRequirement[] TargetOptionalEffects()=>[
        new("geometry",true,["forward-v1"]),new("bloom",false,["bloom-v1","omit"]),new("anti-aliasing",false,["fxaa-v1","omit"])
    ];

    // Public game-side expressions. The profile owns only explicitly requested presentation effects.
    private static ShaderProgram TargetFogProgram(bool history=false,bool invalid=false)
    {
        var b=new ShaderGraphBuilder();var uv=b.Input<ShaderFloat2>("uv");
        var source=b.Sample(b.ColorBuffer("source"),uv,b.Constant(0f));
        var distance=b.Input<ShaderFloat>("cameraDistance");
        if(invalid)distance=b.Divide(distance,b.Constant(0f));
        var amount=b.Subtract(b.Constant(1f),b.Exp(b.Multiply(b.Constant(-1f),b.Multiply(distance,b.Uniform<ShaderFloat>("density")))));
        var depth=b.SampleDepth(b.Depth2D("sceneDepth"),uv);
        var fog=b.Select(b.Less(depth,b.Constant(1f)),b.Select(b.Input<ShaderBool>("surfaceValid"),b.Lerp(source,b.Uniform<ShaderFloat4>("fogColor",ShaderSemantic.LinearColor),amount),source),source);
        if(history)fog=b.Lerp(fog,b.Sample(b.ColorBuffer("previous"),uv,b.Constant(0f)),b.Constant(.5f));
        return b.Build(history?"targetTemporalFog":"targetDistanceFog",fog);
    }

    private static ColorPipelinePlan TargetPlan(PostShaderPackage fog,RenderTargetProfile profile,RenderDeviceCapabilities capabilities,bool history=false,float density=.06f)
    {
        var b=new RenderTargetCompositionBuilder();var forward=b.Forward("geometry","main-scene","main-view");
        var samples=new Dictionary<string,ColorSampleBinding>{{"source",ColorSampleBinding.Color(forward.Color)},{"sceneDepth",ColorSampleBinding.Depth(forward.Depth)}};
        RenderHistory? previous=null;
        if(history){previous=b.Colors.History("trail",initial:new(.05f,.1f,.2f,1));samples.Add("previous",ColorSampleBinding.History(previous));}
        var linear=b.Colors.Shader("fog",forward.Color,fog,ViewFogUniforms(density),samples:samples);
        if(previous is not null)b.Colors.StoreHistory(previous,linear);
        return b.Compile(linear,profile,capabilities,TargetOptionalEffects());
    }

    private static ColorPipelinePlan TargetManualStandard(PostShaderPackage fog)
    {
        var b=new ColorPipelineBuilder();var linear=b.Shader("fog",b.SceneColor,fog,ViewFogUniforms(.06f),samples:new Dictionary<string,ColorSampleBinding>{{"source",ColorSampleBinding.Color(b.SceneColor)},{"sceneDepth",ColorSampleBinding.Depth()}});
        return b.Build(b.Fxaa("target-fxaa",b.ToneMap("target-tone",b.Bloom("target-bloom",linear))));
    }

    private static int TargetCompositionRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildFiles=Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal).Select(p=>new PipelineFile(Path.GetFileName(p),Hash(File.ReadAllBytes(p)))).ToArray();report.BuildHash=Hash(Encoding.UTF8.GetBytes(string.Join('\n',report.BuildFiles.Select(f=>f.Path+"="+f.Sha256))));
        try
        {
            var fog=CookSampling(options["--engine-root"],output,"target-fog",TargetFogProgram());
            var temporal=CookSampling(options["--engine-root"],output,"target-temporal",TargetFogProgram(true));
            var failure=CookSampling(options["--engine-root"],output,"target-failure",TargetFogProgram(false,true));
            var temporalFailure=CookSampling(options["--engine-root"],output,"target-temporal-failure",TargetFogProgram(true,true));
            var material=CookSurface(options["--engine-root"],output,"target-material",MaterialShaderAuthoring.SurfaceFragment("surface-glow"));
            TargetCompositionCpuChecks(fog,temporal,failure,output);
            if(gpu)
            {
                string shaders=Path.GetFullPath(options["--shaders"]);
                var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json")){MaterialPackage=material};
                TargetCompositionGpuChecks(paths,new(Path.Combine(shaders,"effects.comp.spv")),fog,temporal,temporalFailure,material,report,output);report.GpuStatus="passed";
            }
            report.Status="passed";
        }catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n",new UTF8Encoding(false));Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),null,report.Failure),PipelineJson.Default.PipelineCommandResult));return report.Status=="passed"?0:1;
    }

    private static void TargetCompositionCpuChecks(PostShaderPackage fog,PostShaderPackage temporal,PostShaderPackage failure,string output)
    {
        var capabilities=TargetDeclaredCapabilities();var exposed=capabilities.Implementations;exposed[0]="mutated";
        Check("target-owned-capabilities",!capabilities.Implementations.Contains("mutated")&&capabilities.Supports("forward-v1")&&capabilities.Origin=="declared","Declared compile facts are owned and distinguishable from live physical-device observations.");
        var standard=TargetPlan(fog,RenderTargetProfile.WindowsStandard,capabilities);var light=TargetPlan(fog,RenderTargetProfile.WindowsLight,capabilities);
        using(var summary=JsonDocument.Parse(RenderTargetCompositionJson.WriteSummary(standard.Composition!)))
            Check("target-legacy-inspect-budget",summary.RootElement.GetProperty("budgetBytes").GetInt64()==65536&&summary.RootElement.GetProperty("budgetSource").GetString()=="legacy-profile","旧presetのInspect上限を維持。");
        Check("target-profile-passes",standard.Inspect().Select(p=>p.Kind).SequenceEqual(new[]{"shader","bloom","tone","fxaa"})&&light.Inspect().Select(p=>p.Kind).SequenceEqual(new[]{"shader","tone"}),"Both retain the same authored Fog pass; permitted quality effects alone differ.");
        Check("target-producer-resource-closure",standard.Composition!.InspectPasses().SelectMany(p=>p.Outputs).All(id=>standard.Composition.InspectResources().Any(r=>r.Id==id)),"Every declared Forward and compute output resolves a named owned resource declaration.");
        Check("target-public-forward-handles",new RenderTargetCompositionBuilder().Forward("geometry","scene","view").Color.ColorSpace==ShaderSemantic.LinearColor,"Public Forward exposes an owned linear HDR color producer.");
        foreach(var fixture in new[]{("target-standard-plan.json",standard),("target-light-plan.json",light),("target-failure-plan.json",TargetPlan(failure,RenderTargetProfile.WindowsLight,capabilities)),("target-history-plan.json",TargetPlan(temporal,RenderTargetProfile.WindowsStandard,capabilities,true))})
        {
            string path=Path.Combine(output,fixture.Item1);File.WriteAllText(path,ColorPipelineJson.Write(fixture.Item2),new UTF8Encoding(false));var roundtrip=ColorPipelineJson.Load(path);
            Check("target-owned-manifest-"+fixture.Item1,ColorPipelineJson.Write(roundtrip)==ColorPipelineJson.Write(fixture.Item2)&&roundtrip.Composition is not null,"Schema4 roundtrip retains profile, requirements, decisions and concrete shader references.");
        }
        var repeated=new RenderTargetCompositionBuilder();var f=repeated.Forward("geometry","scene","view");var authored=repeated.Colors.Shader("fog",f.Color,fog,ViewFogUniforms(.06f),samples:new Dictionary<string,ColorSampleBinding>{{"source",ColorSampleBinding.Color(f.Color)},{"sceneDepth",ColorSampleBinding.Depth(f.Depth)}});
        var a=repeated.Compile(authored,RenderTargetProfile.WindowsStandard,capabilities,TargetOptionalEffects());var z=repeated.Compile(authored,RenderTargetProfile.WindowsLight,capabilities,TargetOptionalEffects());
        var msaa=repeated.Compile(authored,RenderTargetProfile.WindowsForwardFxaa.WithMsaa(RenderMsaaSamples.Four),capabilities);
        Check("target-msaa-without-fxaa-pass",msaa.Composition!.InspectSelections().Any(s=>s.Requirement=="anti-aliasing"&&s.Selected=="msaa-4-v1")
            &&msaa.Inspect().Select(p=>p.Kind).SequenceEqual(new[]{"shader","tone"}),"MSAA selects a Forward attachment mode without generating a post pass.");
        Check("target-compile-nonmutating",a.Inspect().Length==4&&z.Inspect().Length==2&&repeated.Colors.Build(repeated.Colors.ToneMap("check-encode",authored)).Inspect().Length==2,"Compiling profiles clones the authoring declaration; generated passes never accumulate or mutate it.");
        var none=new RenderTargetCompositionBuilder();Reject("target-forward-required",()=>none.Compile(none.Colors.SceneColor,RenderTargetProfile.WindowsLight,capabilities));
        Reject("target-forward-single",()=>repeated.Forward("other","scene","view"));
        var owner=new RenderTargetCompositionBuilder();_=owner.Forward("geometry","scene","view");Reject("target-foreign-output",()=>owner.Compile(new ColorPipelineBuilder().SceneColor,RenderTargetProfile.WindowsLight,capabilities));
        var encoded=new RenderTargetCompositionBuilder();var ef=encoded.Forward("geometry","scene","view");var srgb=encoded.Colors.ToneMap("encoded",ef.Color);Reject("target-linear-output-required",()=>encoded.Compile(srgb,RenderTargetProfile.WindowsLight,capabilities));
        var missing=new RenderTargetCompositionBuilder();var mf=missing.Forward("geometry","scene","view");Reject("target-required-forward-missing",()=>missing.Compile(mf.Color,RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities(["tone-v1"])));
        var strict=new RenderTargetCompositionBuilder();var sf=strict.Forward("geometry","scene","view");Reject("target-unauthorized-omission",()=>strict.Compile(sf.Color,RenderTargetProfile.WindowsLight,capabilities,[new("geometry",true,["forward-v1"]),new("bloom",false,["bloom-v1"])]));
        Reject("target-required-unknown-expression",()=>strict.Compile(sf.Color,RenderTargetProfile.WindowsStandard,capabilities,[new("geometry",true,["forward-v1"]),new("reflection",true,["ssr-v1","rt-v1"])]));
        Reject("target-other-target-not-certified",()=>new RenderTargetProfile("quest",1,"Quest3",["forward-v1"]));
        Reject("target-foreign-depth",()=>strict.Colors.Shader("foreign-depth",sf.Color,fog,ViewFogUniforms(.06f),samples:new Dictionary<string,ColorSampleBinding>{{"source",ColorSampleBinding.Color(sf.Color)},{"sceneDepth",ColorSampleBinding.Depth(f.Depth)}}));
        Check("target-static-identity",standard.Composition!.Identity!=light.Composition!.Identity&&standard.Composition.Identity==TargetPlan(fog,RenderTargetProfile.WindowsStandard,capabilities,density:.1f).Composition!.Identity,"Profile topology affects static identity; dynamic Uniform values do not force a recook.");
        var selected=standard.Composition.InspectSelections();selected[0].Allowed[0]="mutated";var resources=standard.Composition.InspectResources();resources[0].Usage[0]="mutated";var passes=standard.Composition.InspectPasses();passes[0].Inputs[0]="mutated";
        Check("target-owned-selection-inspection",standard.Composition.InspectSelections()[0].Allowed[0]!="mutated"&&standard.Composition.InspectResources()[0].Usage[0]!="mutated"&&standard.Composition.InspectPasses()[0].Inputs[0]!="mutated","Selection reasons and nested resource/pass declarations cannot mutate the compiled composition.");
        File.WriteAllText(Path.Combine(output,"target-standard-inspection.json"),RenderTargetCompositionJson.Write(standard.Composition),new UTF8Encoding(false));File.WriteAllText(Path.Combine(output,"target-light-inspection.json"),RenderTargetCompositionJson.Write(light.Composition),new UTF8Encoding(false));
        var tampered=JsonNode.Parse(ColorPipelineJson.Write(standard))!;tampered["output"]="target-tone";string invalidPath=Path.Combine(output,"target-invalid-output.json");File.WriteAllText(invalidPath,tampered.ToJsonString(),new UTF8Encoding(false));Reject("target-invalid-output-chain",()=>ColorPipelineJson.Load(invalidPath));
        TargetCompositionAdditionalCpuChecks(fog,temporal,capabilities,standard,output);
    }

    private static void TargetCompositionAdditionalCpuChecks(PostShaderPackage fog,PostShaderPackage temporal,RenderDeviceCapabilities capabilities,ColorPipelinePlan standard,string output)
    {
        var temporalStandard=TargetPlan(temporal,RenderTargetProfile.WindowsStandard,capabilities,true,density:.13f);
        var recompiled=RenderTargetCompositionBuilder.Recompile(temporalStandard,RenderTargetProfile.WindowsLight,capabilities);
        var directLight=TargetPlan(temporal,RenderTargetProfile.WindowsLight,capabilities,true,density:.13f);
        var before=temporalStandard.Inspect()[0];var after=recompiled.Inspect()[0];
        Check("target-recompile-retains-authoring",recompiled.Composition!.Profile.Id=="windows-light"&&recompiled.Composition.Identity==directLight.Composition!.Identity&&recompiled.Composition.Identity!=temporalStandard.Composition!.Identity
            &&after.ShaderCacheKey==before.ShaderCacheKey&&after.Uniforms["density"].SequenceEqual(before.Uniforms["density"])&&after.Samples.SequenceEqual(before.Samples)&&recompiled.InspectHistory().SequenceEqual(temporalStandard.InspectHistory())&&temporalStandard.Inspect().Length==4,
            "Changing quality profile preserves authored shader, current numeric values, sampled resources and History initialization/stores without mutating the old plan.");
        var geometry=new RenderTargetCompositionBuilder();var source=geometry.Forward("geometry","scene","view");var simple=geometry.Compile(source.Color,RenderTargetProfile.WindowsLight,capabilities,[new("geometry",true,["forward-v1"])]);
        foreach(string effect in new[]{"bloom","fxaa"})
        {
            var invalid=JsonNode.Parse(ColorPipelineJson.Write(simple))!;var passes=invalid["passes"]!.AsArray();
            if(effect=="bloom"){passes.Insert(0,new JsonObject{{"id","target-bloom"},{"kind","bloom"},{"input","scene"}});passes[1]!["input"]="target-bloom";}
            else{passes.Add((JsonNode)new JsonObject{{"id","target-fxaa"},{"kind","fxaa"},{"input","target-tone"}});invalid["output"]="target-fxaa";}
            string path=Path.Combine(output,"target-unrequested-"+effect+".json");File.WriteAllText(path,invalid.ToJsonString(),new UTF8Encoding(false));Reject("target-generated-effect-needs-selection-"+effect,()=>ColorPipelineJson.Load(path));
        }
        Check("target-device-format-identity",standard.Composition!.Identity!=TargetPlan(fog,RenderTargetProfile.WindowsStandard,TargetDeclaredCapabilities(depthFormat:"D16_UNORM")).Composition!.Identity,"The selected native depth format participates in the static execution variant identity.");
        var initial=JsonNode.Parse(ColorPipelineJson.Write(temporalStandard))!;initial["histories"]![0]!["initial"]![0]=.075f;string initialPath=Path.Combine(output,"target-history-other-initial.json");File.WriteAllText(initialPath,initial.ToJsonString(),new UTF8Encoding(false));
        Check("target-history-initial-identity",ColorPipelineJson.Load(initialPath).Composition!.Identity!=temporalStandard.Composition!.Identity,"Different initial History float bits change cold render behavior and therefore the static identity.");
        var collision=new RenderTargetCompositionBuilder();var cf=collision.Forward("user-fog","scene","view");var authored=collision.Colors.Shader("fog",cf.Color,fog,ViewFogUniforms(.06f),samples:new Dictionary<string,ColorSampleBinding>{{"source",ColorSampleBinding.Color(cf.Color)},{"sceneDepth",ColorSampleBinding.Depth(cf.Depth)}});
        Reject("target-forward-pass-id-collision",()=>collision.Compile(authored,RenderTargetProfile.WindowsLight,capabilities));
        var resources=new GraphResource[]{new("source","buffer","float32",false,null),new("output","buffer","float32",false,null)};
        var writeAccesses=new GraphAccess[]{new("source","compute-write")};var readAccesses=new GraphAccess[]{new("source","compute-read"),new("output","compute-write")};var afterPasses=new[]{"write"};
        var declarations=new GraphPass[]{new("write","producer",writeAccesses,[],"game", ""),new("read","consumer",readAccesses,afterPasses,"game", "")};var definition=new RenderGraphDefinition(resources,declarations);var compiled=RenderGraphCompiler.Compile(definition);
        resources[0]=new("caller-mutated","buffer","float32",false,null);writeAccesses[0]=new("caller-mutated","compute-write");afterPasses[0]="caller-mutated";
        Check("target-graph-authoring-array-isolation",compiled.Resources[0].Id=="source"&&compiled.Passes[0].Accesses[0].ResourceId=="source"&&compiled.Passes[1].After[0]=="write","Caller mutations to resource, access and dependency declaration arrays cannot alter the previously validated graph.");
        resources[0]=new("source","buffer","float32",false,null);writeAccesses[0]=new("source","compute-write");afterPasses[0]="write";
        compiled.Resources[0]=new("output-mutated","buffer","float32",false,null);compiled.Passes[0].Accesses[0]=new("output-mutated","compute-write");compiled.Passes[1].After[0]="output-mutated";Array.Clear(compiled.Barriers);
        var second=RenderGraphCompiler.Compile(definition);
        Check("target-graph-output-array-isolation",second.Resources[0].Id=="source"&&second.Passes[0].Accesses[0].ResourceId=="source"&&second.Passes[1].After[0]=="write"&&second.Barriers.Any(b=>b.ResourceId=="source"&&b.SourceMask=="shader-write"&&b.DestinationMask=="shader-read"),"Mutating a returned graph cannot corrupt the retained authoring declaration or its subsequent compilation.");
    }

    private static RenderSceneFrame TargetScene(string hash)
    {
        var input=Input(hash);var b=new RenderSceneBuilder();foreach(var mesh in input.Scene.Meshes)b.AddMesh(mesh);foreach(var material in input.Scene.Materials)b.AddMaterial(material);
        foreach(var instance in input.Scene.Instances)b.AddInstance(instance.SourceEntityId,input.Scene.Meshes[instance.MeshIndex].Id,input.Scene.Materials[instance.MaterialIndex].Id,instance.World,instance.ObjectId,instance.CastShadow);
        return b.AddCamera("main-view",input.Scene.Camera).BuildFrame(input.Binding,"main-view",profile:input.Profile,shadowEnabled:input.ShadowEnabled,instanced:input.Instanced);
    }

    private static void TargetCompositionGpuChecks(ForwardShaderPaths paths,RenderPipelineShaderPaths effects,PostShaderPackage fog,PostShaderPackage temporal,PostShaderPackage failure,MaterialShaderPackage material,PipelineReport report,string output)
    {
        var settings=new RenderPipelineSettings(40,26,40,26,true,1,.25f,1,1,1,true);var scene=TargetScene(report.BuildHash);var source=scene.ToForwardFrameInput();RenderDeviceCapabilities capabilities;
        using(var probe=new ForwardRenderer(paths,settings,effects))
        {
            report.Device=probe.DeviceInfo;capabilities=probe.Capabilities;
            Check("target-live-device-capabilities",capabilities.Origin!="declared"&&capabilities.DeviceName==probe.DeviceInfo.Name&&capabilities.Supports("forward-v1")&&capabilities.Supports("color-shader-v1"),"Compile consumes actual selected-device format, queue and limit facts; target certification remains separate.");probe.Dispose();report.Teardowns.Add(probe.Resources());
        }
        var standard=TargetPlan(fog,RenderTargetProfile.WindowsStandard,capabilities);var light=TargetPlan(fog,RenderTargetProfile.WindowsLight,capabilities);byte[] baseline;byte[] standardImage;
        using(var manual=new ForwardRenderer(paths,settings,effects with{ColorPipeline=TargetManualStandard(fog)}))
        {baseline=manual.CapturePipeline(source).ColorRgba;manual.Dispose();report.Teardowns.Add(manual.Resources());}
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=standard}))
        {
            var capture=renderer.CaptureComposition(scene,"main-scene");standardImage=capture.ColorRgba;
            Check("target-generated-standard-image",standardImage.SequenceEqual(baseline),"Public Forward/Target composition executes exactly the existing manually authored Forward/Fog/Bloom/Tone/FXAA plan.");
            Check("target-generated-graph-executed",capture.Graph.Passes.Any(p=>p.Id=="forward-pass")&&capture.Graph.Passes.Any(p=>p.Id=="user-fog")&&capture.ExecutedBarriers.Length==capture.Graph.Barriers.Length,"Declaration reaches real geometry, authored dispatch and exact synchronization execution.");
            Check("target-lowered-provenance",standard.Composition!.InspectPasses().SelectMany(p=>p.LoweredPasses).All(id=>capture.Graph.Passes.Any(p=>p.Id==id))&&standard.Composition.InspectResources().All(r=>capture.Graph.Resources.Any(g=>g.Id==r.LoweredResource)),"Every declared producer/resource mapping identifies a pass/resource in the actually executed graph.");
            Reject("target-typed-scene-mismatch",()=>renderer.CaptureComposition(scene,"other-scene"));
            SaveCompositionCapture("target-standard",capture,report,output);long nativeCreated=renderer.Resources().Created;var draw=renderer.DrawComposition(scene,"main-scene");
            Check("target-normal-gpu-only",draw.ColorRgba.Length==0&&renderer.LastReadbackObservation()!.HostMappedBytes==0&&renderer.Resources().Created==nativeCreated,"Normal rendering transfers no image pixels and creates no additional native resources.");renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=light}))
        {var capture=renderer.CaptureComposition(scene,"main-scene");Check("target-shared-scene-light-image",!capture.ColorRgba.SequenceEqual(standardImage)&&source.Scene.Materials[0].AssetSha256==Input(report.BuildHash).Scene.Materials[0].AssetSha256,"The identical Scene/Material/Shader produces the explicitly lighter effect composition.");SaveCompositionCapture("target-light",capture,report,output);renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
        byte[] payload=DevelopmentPipelinePackage.Create(material,null,settings,paths,effects.EffectsCompute,standard);File.WriteAllBytes(Path.Combine(output,"target-pipeline.dpv2"),payload);
        var owned=DevelopmentPipelinePackage.Load(payload);Check("target-owned-pipeline",owned.PayloadVersion==2&&owned.ColorPipeline?.Composition is not null&&payload.Length<=DevelopmentPipelinePackage.MaximumBytes,"DPV2 closure owns profile selection and shader/material products within the existing payload budget.");
        string authoring=Path.Combine(output,"cook-target-fog"),detached=authoring+"-detached";Directory.Move(authoring,detached);
        try{using var restored=owned.CreateRenderer();Check("target-detached-gpu-restore",restored.CaptureComposition(scene,"main-scene").ColorRgba.SequenceEqual(standardImage),"A new renderer executes the saved composition without its original authoring folder.");restored.Dispose();report.Teardowns.Add(restored.Resources());}
        finally{Directory.Move(detached,authoring);}
        var warmPlan=TargetPlan(temporal,RenderTargetProfile.WindowsStandard,capabilities,true);var coldLight=TargetPlan(temporal,RenderTargetProfile.WindowsLight,capabilities,true);var bad=TargetPlan(failure,RenderTargetProfile.WindowsLight,capabilities,true);
        using(var session=new PipelineDevelopmentSession(paths,settings,effects with{ColorPipeline=warmPlan}))
        using(var control=new ForwardRenderer(paths,settings,effects with{ColorPipeline=warmPlan}))
        using(var cold=new ForwardRenderer(paths,settings,effects with{ColorPipeline=coldLight}))
        {
            for(int i=0;i<2;i++){_=session.Capture(source);_=control.CapturePipeline(source);}
            var denied=session.TryApplyComposition(1,bad,settings,effects,scene,"main-scene");
            Check("target-failure-keeps-warm-history",!denied.Applied&&denied.Revision==1&&denied.Code=="COLOR_PASS_NONFINITE_RESULT"&&denied.CandidateTeardown?.Live==0&&session.Capture(source).ColorRgba.SequenceEqual(control.CapturePipeline(source).ColorRgba),"A failed profile candidate keeps the complete old renderer and its warm temporal pixels.");if(denied.CandidateTeardown is {} rejected)report.Teardowns.Add(rejected);
            var applied=session.TryApplyComposition(1,coldLight,settings,effects,scene,"main-scene");
            Check("target-success-cold-policy",applied.Applied&&applied.Revision==2&&applied.PreviousTeardown?.Live==0&&applied.Frame!.ColorRgba.SequenceEqual(cold.CapturePipeline(source).ColorRgba),"A valid same-device profile replacement follows the explicit cold History policy and reclaims the completed old renderer.");if(applied.PreviousTeardown is {} previous)report.Teardowns.Add(previous);
            Check("target-followup-history",session.Capture(source).ColorRgba.SequenceEqual(cold.CapturePipeline(source).ColorRgba),"Following draws accumulate independently from the new cold declaration.");
            session.Dispose();control.Dispose();cold.Dispose();report.Teardowns.Add(session.Resources());report.Teardowns.Add(control.Resources());report.Teardowns.Add(cold.Resources());
        }
        Check("target-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"Every capability probe, normal renderer and transaction candidate is reclaimed.");
    }
}
