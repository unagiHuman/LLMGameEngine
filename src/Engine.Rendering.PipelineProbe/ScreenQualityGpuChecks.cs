using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int QualityWidth=16,QualityHeight=16;
    private static void ScreenQualityCpu()
    {
        void Rejection(string name,Action f){try{f();}catch(ShaderBuildException e){Check(name,true,e.Diagnostic.Code);return;}catch(RenderContractException e){Check(name,true,e.Code);return;}throw new RenderContractException("VERIFY_REJECTION_"+name);}
        var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv");var source=g.StorageBuffer("source");
        var p=g.Build("conditional",g.SampleWhen(source,uv,g.Constant(0f),g.Uniform<ShaderBool>("enabled"),g.Constant(Vector4.One)));
        int calls=0;var off=ShaderEvaluator.Evaluate(p,new Dictionary<string,Vector4>{{"uv",new(.5f,.5f,0,0)},{"enabled",Vector4.Zero}},(_,_,_)=>{calls++;return Vector4.Zero;});
        Check("quality-conditional-cpu-false",off==Vector4.One&&calls==0,"False returns explicit fallback without sampler access.");
        var on=ShaderEvaluator.Evaluate(p,new Dictionary<string,Vector4>{{"uv",new(.5f,.5f,0,0)},{"enabled",Vector4.One}},(_,_,_)=>{calls++;return new(2,3,4,5);});
        Check("quality-conditional-cpu-true",on==new Vector4(2,3,4,5)&&calls==1,"True performs exactly one resource fetch.");
        Check("quality-conditional-ir12",p.IrSchemaVersion==12&&ShaderProgram.ParseJson(p.CanonicalJson).IrSha256==p.IrSha256,"Only conditional sampling selects IR12, with owned canonical roundtrip.");
        var node=System.Text.Json.Nodes.JsonNode.Parse(p.CanonicalJson)!.AsObject();node["schemaVersion"]=3;Rejection("quality-conditional-schema-forgery",()=>ShaderProgram.ParseJson(node.ToJsonString()));
        var other=new ShaderGraphBuilder();Rejection("quality-conditional-owner",()=>other.SampleWhen(source,other.Constant(Vector2.Zero),other.Constant(0f),other.Constant(false),other.Constant(Vector4.One)));
        var bad=new ShaderGraphBuilder();var s=bad.StorageBuffer("s");Rejection("quality-conditional-semantic",()=>bad.Build("bad",bad.SampleWhen(s,bad.Constant(Vector2.Zero),bad.Constant(0f),bad.Constant(false),bad.Constant(Vector4.One,ShaderSemantic.LinearColor))));
        var depth=new ShaderGraphBuilder();var dv=depth.SampleDepthWhen(depth.Depth2D("d"),depth.Constant(Vector2.Zero),depth.Constant(false),depth.Constant(1f));
        Check("quality-depth-branch-source",ComputeShaderAuthoring.Generate(depth.Build("depthBranch",depth.Compose(depth.Broadcast(dv),depth.Constant(1f)))).GeneratedSource.Contains("[branch] if",StringComparison.Ordinal),"Source contains an actual resource-fetch branch, not an eager Select.");
        foreach(bool overflowUv in new[]{false,true})
        {
            var q=new ShaderGraphBuilder();var resource=q.ColorBuffer("c");var quv=q.Constant(new Vector2(.5f));var fallback=q.Constant(Vector4.One,ShaderSemantic.LinearColor);
            if(overflowUv)quv=q.Scale(quv,q.Constant(float.MaxValue))*q.Constant(new Vector2(4));
            else fallback=q.Scale(q.Scale(fallback,q.Constant(float.MaxValue)),q.Constant(2f));
            var invalid=q.Build("overflow",q.SampleWhen(resource,quv,q.Constant(0f),q.Constant(!overflowUv),fallback));
            Rejection("quality-conditional-overflow-input-"+overflowUv,()=>ShaderEvaluator.Evaluate(invalid,new Dictionary<string,Vector4>(),(_,_,_)=>Vector4.One));
        }
        var mono=new ShaderGraphBuilder();var monotonic=RenderViewShader.DepthIsMonotonic(mono,mono.Constant(new Vector2(.5f)));
        var monotonicProgram=mono.Build("monotonicDepth",mono.Select(monotonic,mono.Constant(Vector4.One),mono.Constant(Vector4.Zero)));
        Check("quality-monotonic-query-ir12",monotonicProgram.Resources.Length==0&&monotonicProgram.IrSchemaVersion==12&&ShaderProgram.ParseJson(monotonicProgram.CanonicalJson).IrSha256==monotonicProgram.IrSha256,"Resource-free View query has an owned IR12 roundtrip.");
        foreach(bool perspective in new[]{false,true})Check("quality-monotonic-standard-"+perspective,ShaderEvaluator.Evaluate(monotonicProgram,new Dictionary<string,Vector4>(),RenderViewInputs.Create(SfxCamera(perspective)),16,16)==Vector4.One,"Standard projection proves increasing View depth without a pole.");
        var reverse=SfxCamera();var reverseVp=reverse.ViewProjection;reverseVp.M13=-reverseVp.M13;reverseVp.M23=-reverseVp.M23;reverseVp.M33=-reverseVp.M33;reverseVp.M43=1-reverseVp.M43;
        Check("quality-monotonic-reversed",!RenderViewInputs.Create(reverse with{ViewProjection=reverseVp}).DepthIsMonotonic(new(.5f)),"Reversed depth provides no increasing-depth culling proof.");
        var poleInverse=Matrix4x4.Identity;poleInverse.M34=2;poleInverse.M44=-1;Matrix4x4.Invert(poleInverse,out var poleVp);
        Check("quality-monotonic-pole",!RenderViewInputs.Create(reverse with{ViewProjection=poleVp}).DepthIsMonotonic(new(.5f)),"A homogeneous pole inside the depth interval prevents culling proof.");
    }
    private sealed class QualityDefinitions {internal RenderShaderParameter<ShaderFloat> Tolerance=null!;internal RenderShaderDefinition Ao=null!;internal RenderStorageBuffer[] Levels=[];}
    private static RenderShaderDefinition QualityMaterial()
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var s=b.MaterialSurface();
        return b.BuildSurface("qualityMirror",s with{Normal=b.Graph.Constant(Vector3.Normalize(new(.835f,0,.55f)),ShaderSemantic.WorldNormal),Roughness=b.Graph.Constant(.08f),LightingRadiance=b.Graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor),Emission=b.Graph.Constant(new Vector3(.15f,.2f,.25f),ShaderSemantic.LinearColor)});
    }
    private static RenderSceneFrame QualityScene(string hash,bool perspective=false,bool owned=false,ForwardCamera? camera=null,float targetDepth=-.425f)
    {
        var builder=new RenderSceneBuilder();var material=Input(hash).Scene.Materials[0];builder.AddMesh(ForwardGeometry.Quad());
        builder.AddMaterial(material with{Id="plane",ProgramBinding=owned?null:QualityMaterial().MaterialBinding("plane")});builder.AddMaterial(material with{Id="target",ProgramBinding=owned?null:SfxMaterial(target:true).MaterialBinding("target")});
        builder.AddInstance("plane","quad","plane",Matrix4x4.CreateScale(1.4f,1.8f,1)*Matrix4x4.CreateTranslation(-.6f,0,0),1,false);builder.AddInstance("target","quad","target",Matrix4x4.CreateScale(.65f,1,1)*Matrix4x4.CreateTranslation(.5f,0,targetDepth),2,false);
        return builder.AddCamera("view",camera??SfxCamera(perspective)).BuildFrame(Input(hash).Binding,"view",shadowEnabled:false);
    }
    private static RenderColor QualityCompose(RenderAuthoringComposer c,QualityDefinitions d,bool hierarchy=true,float tolerance=.05f,bool diagnostics=true,int steps=16,int refinements=4)
    {
        c.Material("plane",QualityMaterial());c.Material("target",SfxMaterial(target:true));var scene=c.Forward("scene","world","view");
        var extent=new ScreenDepthExtent(QualityWidth,QualityHeight);
        if(hierarchy)d.Levels=ScreenDepthHierarchyAuthoring.Build(c,"hiz",scene.Depth,extent,3);
        var guide=c.Resources.StorageBuffer("guide",RenderBufferExtent.Render);var ids=c.Resources.StorageBuffer("identity",RenderBufferExtent.Render);
        var gb=new RenderShaderBuilder(RenderShaderKind.Compute);var guv=gb.Graph.Input<ShaderFloat2>("uv");c.Compute("guide",guide,gb.Build("guide",TemporalScreenSpaceEffects.SurfaceGuideRecord(gb.Graph,gb.Graph.SampleDepth(gb.Depth("depth",scene.Depth),guv),gb.Graph.SampleNormal(gb.Normal("normal",scene.Normal),guv))));
        var ib=new RenderShaderBuilder(RenderShaderKind.Compute);c.Compute("identity",ids,ib.Build("identity",RenderMotionShader.SurfaceIdentity(ib.Graph,ib.Motion("motion",scene.Motion),ib.Graph.Input<ShaderFloat2>("uv"))));
        var rawAo=c.Resources.StorageBuffer("ao-raw",RenderBufferExtent.Render);var ab=new RenderShaderBuilder(RenderShaderKind.Compute);var auv=ab.Graph.Input<ShaderFloat2>("uv");
        ab.Graph.RegisterNative(new("checkerVisibility",ShaderValueType.Float,ShaderSemantic.None,[new("uv",ShaderValueType.Float2)],"0.5+(frac((floor(uv.x*16)+floor(uv.y*16))*0.5)!=0?0.2:-0.2)",[ShaderStage.Compute],[]));
        c.Compute("ao-raw",rawAo,ab.Build("aoRaw",TemporalScreenSpaceEffects.AmbientOcclusionRecord(ab.Graph,ab.Graph.Call<ShaderFloat>("checkerVisibility",null,ShaderValue.From(auv)),ab.Graph.Sample(ab.Buffer("guide",guide,TextureFilter.Nearest),auv,ab.Graph.Constant(0f)))));
        RenderShaderDefinition Trace(bool refined,bool data)
        {
            var b=new RenderShaderBuilder(data?RenderShaderKind.Compute:RenderShaderKind.Color);var g=b.Graph;
            var color=b.Color("source",scene.Color,TextureFilter.Nearest);var depth=b.Depth("depth",scene.Depth);var normal=b.Normal("normal",scene.Normal);var rough=b.Roughness("rough",scene.Roughness);
            var max=b.Uniform("distance",2.4f).Expression;var thick=b.Uniform("thickness",.02f).Expression;var rmax=b.Uniform("maxRoughness",.5f).Expression;
            var hit=refined?ScreenSpaceReflectionQuality.TraceRefined(g,color,depth,normal,rough,max,thick,rmax,steps,refinements,hierarchy?ScreenDepthHierarchyAuthoring.Bind(b,"hiz",d.Levels[2],extent,2):null):ScreenSpaceReflection.Trace(g,color,depth,normal,rough,max,thick,rmax,steps);
            if(!data)return b.Build("refinedReflection",TemporalScreenSpaceEffects.ReflectionRecord(g,hit));
            g.RegisterNative(new("hitRecord",ShaderValueType.Float4,ShaderSemantic.None,[new("uv",ShaderValueType.Float2),new("distance",ShaderValueType.Float),new("confidence",ShaderValueType.Float)],"float4(uv,distance,confidence)",[ShaderStage.Compute],[]));
            return b.Build(refined?"refinedHit":"coarseHit",g.Call<ShaderFloat4>("hitRecord",null,ShaderValue.From(hit.HitUv),ShaderValue.From(hit.HitDistance),ShaderValue.From(hit.Confidence)));
        }
        var rawReflection=c.Color("reflection-raw",scene.Color,Trace(true,false));
        if(diagnostics)foreach(bool refine in new[]{false,true}){string id=refine?"hit-refined":"hit-coarse";var buf=c.Resources.StorageBuffer(id,RenderBufferExtent.Render);c.Compute(id,buf,Trace(refine,true));}
        var filteredAo=c.Resources.StorageBuffer("ao-filtered",RenderBufferExtent.Render);var a=new RenderShaderBuilder(RenderShaderKind.Compute);d.Tolerance=a.Uniform("depthTolerance",tolerance);
        d.Ao=a.Build("spatialAo",ScreenSpaceDenoise.AmbientOcclusion(a.Graph,a.Buffer("signal",rawAo,TextureFilter.Nearest),a.Buffer("guide",guide,TextureFilter.Nearest),a.Buffer("identity",ids,TextureFilter.Nearest),d.Tolerance.Expression,a.Uniform("normalCos",.9f).Expression));c.Compute("ao-filtered",filteredAo,d.Ao);
        var r=new RenderShaderBuilder();var filteredReflection=c.Color("reflection-filtered",rawReflection,r.Build("spatialReflection",ScreenSpaceDenoise.Reflection(r.Graph,r.Color("signal",rawReflection,TextureFilter.Nearest),r.Buffer("guide",guide,TextureFilter.Nearest),r.Buffer("identity",ids,TextureFilter.Nearest),r.Uniform("depthTolerance",tolerance).Expression,r.Uniform("normalCos",.9f).Expression)));
        var composite=new RenderShaderBuilder();var cg=composite.Graph;var uv=cg.Input<ShaderFloat2>("uv");var color=cg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        var shaded=TemporalScreenSpaceEffects.ApplyAmbientOcclusion(cg,color,cg.Sample(composite.Buffer("ao",filteredAo,TextureFilter.Nearest),uv,cg.Constant(0f)),cg.Constant(.6f));
        return c.Color("composite",scene.Color,composite.Build("composite",TemporalScreenSpaceEffects.AddReflection(cg,shaded,cg.Sample(composite.Color("reflection",filteredReflection,TextureFilter.Nearest),uv,cg.Constant(0f)),cg.Constant(.6f))));
    }
    private static void ScreenQualityGpu(string shaders,string output,PipelineReport report,ShaderDevelopmentCooker cooker,RenderAuthoringJob job)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(QualityWidth,QualityHeight,QualityWidth,QualityHeight);
        using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;var defs=new QualityDefinitions();var scene=QualityScene(report.BuildHash);
        var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>QualityCompose(c,defs),RenderTargetProfile.WindowsLight);
        Check("quality-public-gpu-apply",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");if(applied.Application?.PreviousTeardown is{}initial)report.Teardowns.Add(initial);
        for(int mode=0;mode<3;mode++)
        {
            bool perspective=mode==1;var camera=SfxCamera(perspective);if(mode==2){var vp=camera.ViewProjection;vp.M13+=.15f;camera=camera with{ViewProjection=vp};}
            scene=QualityScene(report.BuildHash,perspective,camera:camera);var frame=session.Capture(scene.ToForwardFrameInput());
            
            var guide=session.ReadPipelineTensor("user-buffer-guide");var ids=session.ReadPipelineTensor("user-buffer-identity");var rawAo=session.ReadPipelineTensor("user-buffer-ao-raw");var rawSsr=session.ReadPipelineTensor("user-color-reflection-raw");
            Close("quality-spatial-ao-oracle-"+mode,QualityFilterOracle(rawAo,guide,ids,camera,false,.05f),session.ReadPipelineTensor("user-buffer-ao-filtered"));
            Close("quality-spatial-reflection-oracle-"+mode,QualityFilterOracle(rawSsr,guide,ids,camera,true,.05f),session.ReadPipelineTensor("user-color-reflection-filtered"));
            var baseDepth=Enumerable.Range(0,QualityWidth*QualityHeight).Select(i=>guide[i*4]).ToArray();
            DepthHierarchyCompare("quality-real-hiz-"+mode,baseDepth,new(QualityWidth,QualityHeight),defs.Levels,session.ReadPipelineTensor);
            var objectIds=Enumerable.Range(0,QualityWidth*QualityHeight).Select(i=>(uint)ids[i*4]|((uint)ids[i*4+1]<<16)).ToArray();
            var hit=session.ReadPipelineTensor("user-buffer-hit-refined");var expected=QualityTraceOracle(baseDepth,objectIds,camera);Close("quality-refined-hit-oracle-"+mode,expected,hit);
            var coarse=session.ReadPipelineTensor("user-buffer-hit-coarse");int refinedHits=Enumerable.Range(0,QualityWidth*QualityHeight).Count(i=>hit[i*4+2]>0);int added=Enumerable.Range(0,QualityWidth*QualityHeight).Count(i=>hit[i*4+2]>0&&coarse[i*4+2]==0);
            Check("quality-refinement-recovers-hit-"+mode,(mode!=0||added>0)&&Enumerable.Range(0,QualityWidth*QualityHeight).Where(i=>coarse[i*4+2]>0).All(i=>hit[i*4+2]>0),"Current refined hits="+refinedHits+", recovered coarse misses="+added);
            Check("quality-current-miss-preserved-"+mode,Enumerable.Range(0,QualityWidth*QualityHeight).Where(i=>rawSsr[i*4+3]==0).All(i=>session.ReadPipelineTensor("user-color-reflection-filtered")[i*4+3]==0),"A spatial pass cannot fill a current SSR miss with a neighboring hit.");
            var aoFiltered=session.ReadPipelineTensor("user-buffer-ao-filtered");double rawVariance=Enumerable.Range(0,QualityWidth*QualityHeight).Where(i=>rawAo[i*4+3]>0).Average(i=>Math.Pow(rawAo[i*4]-.5,2));double variance=Enumerable.Range(0,QualityWidth*QualityHeight).Where(i=>rawAo[i*4+3]>0).Average(i=>Math.Pow(aoFiltered[i*4]-.5,2));
            Check("quality-spatial-variance-"+mode,variance<rawVariance,"Controlled AO variance "+rawVariance+" -> "+variance+"; quality fixture only.");
            PngCapture.Write(Path.Combine(output,"quality-"+mode+".png"),frame.ColorRgba,QualityWidth,QualityHeight);
        }
        scene=QualityScene(report.BuildHash);var stable=session.Capture(scene.ToForwardFrameInput()).ColorRgba;var revision=session.Revision;
        var bad=job.TryApply(session,revision,scene,"world",settings,effects,c=>QualityCompose(c,new(),tolerance:0),RenderTargetProfile.WindowsLight);
        Check("quality-invalid-filter-retains",!bad.Applied&&session.Revision==revision&&session.Capture(scene.ToForwardFrameInput()).ColorRgba.SequenceEqual(stable),bad.Diagnostics.FirstOrDefault()?.Code??"Rejected");if(bad.Application?.CandidateTeardown is{}failed)report.Teardowns.Add(failed);
        var invalidCoordinate=job.TryApply(session,revision,scene,"world",settings,effects,c=>
        {
            c.Material("plane",QualityMaterial());c.Material("target",SfxMaterial(target:true));var forward=c.Forward("scene","world","view");var b=new RenderShaderBuilder();var g=b.Graph;
            g.RegisterNative(new("nonfiniteUv",ShaderValueType.Float2,ShaderSemantic.None,[],"float2(asfloat(2143289344),0)",[ShaderStage.Compute],[]));var uv=g.Call<ShaderFloat2>("nonfiniteUv");
            return c.Color("invalid-coordinate",forward.Color,b.Build("invalidCoordinate",g.SampleWhen(b.Color("source",forward.Color,TextureFilter.Nearest),uv,g.Constant(0f),g.Constant(false),g.Constant(Vector4.One,ShaderSemantic.LinearColor))));
        },RenderTargetProfile.WindowsLight);
        Check("quality-disabled-nonfinite-gpu-retains",!invalidCoordinate.Applied&&session.Revision==revision&&session.Capture(scene.ToForwardFrameInput()).ColorRgba.SequenceEqual(stable),invalidCoordinate.Diagnostics.FirstOrDefault()?.Code??"Rejected");if(invalidCoordinate.Application?.CandidateTeardown is{}coordinateFailure)report.Teardowns.Add(coordinateFailure);
        var created=session.Resources().Created;job.SetParameters(session,session.Revision,"ao-filtered",defs.Ao.WithParameter(defs.Tolerance,.06f));Check("quality-value-no-cook",session.Resources().Created==created,"Parameter update preserves the cooked shader and native resources.");
        stable=session.Capture(scene.ToForwardFrameInput()).ColorRgba;
        var saveReady=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>QualityCompose(c,new(),tolerance:.06f,diagnostics:false,steps:16,refinements:4),RenderTargetProfile.WindowsLight);
        Check("quality-explicit-saving-profile",saveReady.Applied,"Author retains 16 march/4 refinement steps and explicitly removes two inspection-only products; no engine pass deletion or automatic quality substitution.");if(saveReady.Application?.PreviousTeardown is{}replaced)report.Teardowns.Add(replaced);
        stable=session.Capture(scene.ToForwardFrameInput()).ColorRgba;
        byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"quality.dpv"),saved);var owned=DevelopmentPipelinePackage.Load(saved);
        Check("quality-owned-budget",saved.Length<=512*1024&&owned.ColorPipeline!.ShaderPackage("user-reflection-raw").Program.IrSchemaVersion==12,"Current numeric and shader declarations fit the existing owned payload budget.");
        Check("quality-owned-storage-validation",DevelopmentMaterialProgramPackageChecks.Verify(saved)>=7,"Compression length, truncation, ownership and mutable public copies remain validated.");
        Check("quality-owned-shader-hashes",saveReady.Build!.RequirePlan().Inspect().Where(p=>p.ShaderCacheKey is not null).All(p=>{var original=saveReady.Build.RequirePlan().ShaderPackage(p.Id);var copy=owned.ColorPipeline!.ShaderPackage(p.Id);return original.Manifest==copy.Manifest&&original.Program.CanonicalJson==copy.Program.CanonicalJson;}),"Every source, IR, reflection and SPIR-V digest remains identical; loading verifies each decoded product against its manifest.");
        if(saved.AsSpan(0,4).SequenceEqual("DPV4"u8)){var mislabeled=saved.ToArray();"DPV3"u8.CopyTo(mislabeled);Reject("quality-packed-version-required",()=>DevelopmentPipelinePackage.Load(mislabeled));}
        using(var restored=owned.CreateRenderer()){Check("quality-owned-cold-restore",restored.CaptureComposition(QualityScene(report.BuildHash,owned:true),"world").ColorRgba.SequenceEqual(stable),"Owned products reconstruct without author source or Cook.");restored.Dispose();report.Teardowns.Add(restored.Resources());}
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
        foreach(var arg in new[]{"screen-quality-restore","--package",Path.Combine(output,"quality.dpv"),"--output",Path.Combine(output,"restored"),"--build-hash",report.BuildHash})start.ArgumentList.Add(arg);
        using(var child=Process.Start(start)!){var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();child.WaitForExit();File.WriteAllText(Path.Combine(output,"restore.log"),stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult());Check("quality-separate-pid-restore",child.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored/color.rgba")).SequenceEqual(stable),"Separate process restores owned products and current values cold.");}
        var draw=session.Draw(scene.ToForwardFrameInput());Check("quality-normal-draw-readback-zero",draw.ColorRgba.Length==0&&session.LastReadbackObservation()!.Copies.Length==0,"Ordinary drawing does not transfer diagnostic images.");
        QualityNpotGpu(job,session,scene,settings,effects,report);
        session.Dispose();report.Teardowns.Add(session.Resources());Check("quality-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"All normal renderers and candidates reclaimed.");
    }
    private static int ScreenQualityRestore(string[] args)
    {
        if(args.Length!=6||args[0]!="--package"||args[2]!="--output"||args[4]!="--build-hash")return 2;
        try{string output=Path.GetFullPath(args[3]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);using var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1])).CreateRenderer();var frame=renderer.CaptureComposition(QualityScene(args[5],owned:true),"world");File.WriteAllBytes(Path.Combine(output,"color.rgba"),frame.ColorRgba);renderer.Dispose();var resources=renderer.Resources();File.WriteAllText(Path.Combine(output,"resources.json"),JsonSerializer.Serialize(resources,PipelineJson.Default.ForwardNativeResources));return resources.Live==0&&resources.AllocationBytes==0?0:1;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
