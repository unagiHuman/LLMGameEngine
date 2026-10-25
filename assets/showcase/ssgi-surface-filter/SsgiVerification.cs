using System.Numerics;
using Engine.Rendering;

namespace Samples.BrowserSurface;

public static class SsgiVerification
{
    public static void Run(RenderAuthoringPlan plan,Action<bool,string> check)
    {
        check(RenderAuthoringPlanJson.Parse(plan.CanonicalJson).Sha256==plan.Sha256,"SSGI complete plan roundtrip");
        var demo=new SceneDemo();var camera=demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput().Scene.Camera;var view=RenderViewInputs.Create(camera);
        check(view.Project(camera.Eye-camera.ViewDirection*3).Valid,"SSGI camera ViewDirection follows the surface-to-eye convention");
        check(plan.InspectPasses().Select(p=>p.Id).SequenceEqual(new[]{"lighting","donor","gi-hiz-1","gi-hiz-2","gi-hiz-3","gi-hiz-4","gi-hiz-5","gi-hiz-6","gi-trace","gi-offscreen","gi-spatial","gi-surface","gi-temporal","gi-composite","tone"}),"SSGI explicit donor trace spatial composite before tone map");
        check(plan.InspectBuffers().Length==12&&plan.InspectBuffers().Where(b=>!b.Id.Contains("-hiz-")).All(b=>b.Extent==RenderAuthoringBufferExtent.RenderLevel(1)),"SSGI four ceil-half RGBA32 signals including packed surface and temporal result");
        check(plan.InspectHistories().Length==2&&plan.UsesMotion,"SSGI two typed ceil-half histories with rigid Motion dependency");
        check(RenderTargetSupport.Check(plan,"windows").CanExecute&&RenderTargetSupport.Check(plan,"webgpu",RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute,"SSGI portable Windows and WebGPU declarations");
        var trace=plan.InspectPasses().Single(p=>p.Id=="gi-trace").Program!;
        check(plan.InspectPasses().Single(p=>p.Id=="gi-spatial").Program!.NativeFunctions.Any(f=>f.Name=="ssgiPlaneWeight"),"surface-plane filtering is explicit in half-resolution spatial pass");
        check(plan.InspectPasses().Single(p=>p.Id=="gi-composite").Program!.NativeFunctions.Any(f=>f.Name=="ssgiPlaneWeight"),"surface-plane filtering also guides full-resolution resolve");
        var legacyFilter=SurfaceRecipe.Plan(true,true,true,false);
        check(legacyFilter.InspectPasses().Single(p=>p.Id=="gi-spatial").Program!.NativeFunctions.Any(f=>f.Name=="ssgiWeight")&&legacyFilter.InspectPasses().Single(p=>p.Id=="gi-trace").Program!.CanonicalJson==trace.CanonicalJson,"legacy view-depth filter remains opt-in compatible with exact ray graph");
        check(trace.Nodes.Length<ShaderGraphBuilder.MaximumNodes&&trace.NativeFunctions.Length<=ShaderGraphBuilder.MaximumNativeFunctions&&trace.UsesFoldRanges,"SSGI bounded ray loop fits existing IR budgets");
        var b=new RenderAuthoringBuilder();var surface=b.GBuffer("test",RenderGBufferLayout.StandardHalf);var g=new ShaderGraphBuilder();g.GBufferSurface();
        var direct=b.GBufferLighting("direct",surface,g.Build("constantLight",g.Constant(Vector4.One,ShaderSemantic.LinearColor)));
        var disabled=ScreenSpaceGlobalIllumination.Compose(b,"disabled",surface,direct,direct,new(){Enabled=false});var disabledPlan=b.Build(b.ToneMap("tone",disabled.Color));
        check(ReferenceEquals(disabled.Color,direct)&&disabled.Raw is null&&disabled.Filtered is null&&disabledPlan.InspectBuffers().Length==0&&disabledPlan.InspectHistories().Length==0&&disabledPlan.InspectPasses().Length==2&&SurfaceRecipe.Plan(false).InspectPasses().Length==2,"SSGI disabled adds no pass buffer or history");
        bool Rejected(ScreenGlobalIlluminationOptions options)
        {try{var graph=new ShaderGraphBuilder();ScreenSpaceGlobalIllumination.Trace(graph,graph.ColorBuffer("c"),graph.Depth2D("d"),graph.NormalBuffer("n"),options);return false;}catch(RenderContractException){return true;}}
        check(Rejected(new(){Motion=true})&&Rejected(new(){Rays=0})&&Rejected(new(){Rays=33})&&Rejected(new(){Steps=7})&&Rejected(new(){Steps=33}),"SSGI ray and step capacity rejected before mutation");
        check(Rejected(new(){MaxDistance=float.NaN})&&Rejected(new(){Thickness=8})&&Rejected(new(){Thickness=0})&&Rejected(new(){Strength=float.PositiveInfinity}),"SSGI nonfinite and invalid world-space settings rejected");
        check(Rejected(new(){SpatialDepthTolerance=0})&&Rejected(new(){SpatialNormalCosine=1.1f})&&Rejected(new(){Strength=-1}),"SSGI invalid denoise and receiver response rejected");
        var state=new ScreenGlobalIlluminationTemporalState();
        var first=state.Prepare(camera,65,33,"static");check(!first.Reuse&&first.Phase==0&&state.Frames==0,"temporal prepare never advances successful clock");
        state.Commit(first);var second=state.Prepare(camera,65,33,"static");check(second.Reuse&&second.Phase==1,"temporal committed static camera admits history");
        check(!state.Prepare(camera,67,33,"static").Reuse&&!state.Prepare(camera,65,33,"moved").Reuse,"resize or scene revision rejects history");
        check(!state.Prepare(camera with{Eye=camera.Eye+new Vector3(10,0,0)},65,33,"static").Reuse&&!state.Prepare(camera,65,33,"static",true).Reuse,"teleport and explicit cut reject history");
        bool stale=false;try{state.Commit(first);}catch(RenderContractException){stale=true;}check(stale&&state.Frames==1,"stale successful receipt is rejected atomically");
        state.Reset();check(state.Frames==0&&!state.Prepare(camera,65,33,"static").Reuse,"cold reset excludes pixel history from game saves");
        check(plan.JsonSchemaVersion==12&&plan.InspectHistories().All(h=>h.Extent==RenderAuthoringBufferExtent.RenderLevel(1)),"schema12 preserves typed half-resolution histories");
        check(plan.InspectHistories().Single(h=>h.ColorSpace==ShaderSemantic.LinearColor).SourceResourceId=="user-buffer-gi-temporal","linear HDR history explicitly stores declared Compute color");
        var resourceBuilder=new RenderAuthoringBuilder();var half=RenderAuthoringBufferExtent.RenderLevel(1);
        var numeric=resourceBuilder.StorageBuffer("signal",half);var shader=new ShaderGraphBuilder();resourceBuilder.Compute("fill",shader.Build("fill",shader.Constant(Vector4.Zero)),numeric);
        var colorHistory=resourceBuilder.History("linear",half);bool Refused(Action action){try{action();return false;}catch(RenderContractException){return true;}}
        check(Refused(()=>resourceBuilder.StoreHistory(colorHistory,numeric))&&Refused(()=>resourceBuilder.StoreColorHistory(colorHistory,numeric,ShaderSemantic.None)),"numeric storage needs explicit matching color meaning for color history");
        var mismatch=resourceBuilder.History("mismatch",RenderAuthoringBufferExtent.RenderLevel(2));check(Refused(()=>resourceBuilder.StoreColorHistory(mismatch,numeric,ShaderSemantic.LinearColor)),"color history rejects mismatched ceil-half extent before storing");
        check(Rejected(new(){HistoryWeight=float.NaN})&&Rejected(new(){HistoryWeight=.96f}),"temporal history weight is finite and bounded");
        var input=demo.Input(demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0));var sc=input.Scene;
        var reactive=new ScreenGlobalIlluminationReactiveState();var r0=reactive.Prepare(sc);
        check(r0.Reset&&r0.Regions.Length==0,"reactive cold metadata requires full reset");reactive.Commit(r0);
        var same=reactive.Prepare(sc);check(!same.Reset&&same.Regions.Length==0,"stable geometry has no reactive region");
        ForwardScene Move(float x)=>sc with{Instances=sc.Instances.Select(i=>i.ObjectId==1?i with{World=i.World*Matrix4x4.CreateTranslation(x,0,0)}:i).ToArray()};
        var moved=reactive.Prepare(Move(1));check(!moved.Reset&&moved.Regions.Length==1,"one moving object keeps bounded local influence");
        check(moved.Regions[0].Contains(new(-3,1,0))&&moved.Regions[0].Contains(new(-2,1,0))&&!moved.Regions[0].Contains(new(100,0,0)),"reactive union contains previous and current geometry with bounded reach");
        check(reactive.Prepare(sc).Regions.Length==0,"uncommitted failed candidate cannot change reactive baseline");reactive.Commit(moved);
        check(reactive.Prepare(Move(1)).Regions.Length==0&&reactive.Prepare(Move(1) with{Instances=Move(1).Instances.Select(i=>i.ObjectId==1?i with{CastShadow=true}:i).ToArray()}).Reset,"successful geometry commit resumes locally; changed shadow caster resets globally");
        check(reactive.Prepare(sc with{Instances=sc.Instances.Where(i=>i.ObjectId!=1).ToArray()}).Regions.Length==1,"deleted donor invalidates its previous influence");
        check(reactive.Prepare(Move(1) with{Instances=Move(1).Instances.Select(i=>i.ObjectId==1?i with{MotionIdentity="new-life"}:i).ToArray()}).Regions.Length==1,"same ID new incarnation is reactive");
        bool receipt=false;try{reactive.Commit(moved);}catch(RenderContractException){receipt=true;}check(receipt,"stale reactive receipt rejected atomically");
        var table=RenderMotionTable.Create(input with{Scene=Move(.1f)},input,1920,1080);
        check(table.Valid&&table.MatchedObjects==6,"rigid motion matches stable identity and transformed world");
        var sphere=sc.Instances.Single(i=>i.ObjectId==2);var fade=sc with{Instances=sc.Instances.Select(i=>i.ObjectId==2?i with{MeshIndex=6,LodCrossfade=new(sphere.MeshIndex,.5f)}:i).ToArray()};
        var fading=input with{Scene=fade};check(RenderMotionTable.Create(fading,input,1920,1080).MatchedObjects==5,"crossfading object rejects motion while five stable objects remain eligible");
        var end=input with{Scene=fade with{Instances=fade.Instances.Select(i=>i with{LodCrossfade=null}).ToArray()}};
        check(RenderMotionTable.Create(end,fading,1920,1080).MatchedObjects==5&&RenderMotionTable.Create(end,end,1920,1080).MatchedObjects==6,"crossfade terminal frame rejects old coverage before stable motion resumes");
        check(!RenderMotionTable.Create(input with{Scene=sc with{Instances=sc.Instances.Select(i=>i with{MotionIdentity="new-life"}).ToArray()}},input,1920,1080).Sample(new(.5f,.5f),.5f,1).Valid,"reused ID never establishes old rigid correspondence");
        check(plan.InspectPasses().Single(p=>p.Id=="gi-temporal").HistoryClockUniforms.Length==33&&trace.NativeFunctions.Any(f=>f.Name=="ssgiRepresentativeUv"),"Motion and four reactive bounds are explicit successful-frame clocks");

        check(plan.InspectBuffers().Where(b=>b.Id.Contains("-hiz-")).Select(b=>b.Extent).SequenceEqual(Enumerable.Range(1,6).Select(RenderAuthoringBufferExtent.RenderLevel)),"Hi-Z declares fused exact Render levels 1 through 6");
        check(trace.Parameters.Any(u=>u.Name=="ssgiTraversal"),"Hi-Z exposes scalar reference comparison toggle");
        check(trace.UsesConditionalRegions&&trace.NativeFunctions.Any(f=>f.Name=="worldRaySpanCell")&&trace.NativeFunctions.Any(f=>f.Name=="screenViewDepthLevelUv")&&trace.NativeFunctions.Any(f=>f.Name=="screenViewDepthValidate"),"Hi-Z uses NPOT cell mapping and range validation");
        check(Rejected(new(){HiZLevel=-1})&&Rejected(new(){HiZLevel=7}),"Hi-Z level capacity rejected before mutation");
        check(Rejected(new(){HiZLevel=3}),"Hi-Z tracing requires an explicit matching Render level");
        var old=SurfaceRecipe.Plan(false);check(old.InspectBuffers().Length==0&&!old.InspectPasses().Any(p=>p.Id.Contains("hiz")),"disabled GI allocates no hierarchy");
        check(Enumerable.Range(0,4).Select(i=>RenderAuthoringBufferExtent.RenderLevel(i).Resolve(65,33)).SequenceEqual(new[]{(65,33),(33,17),(17,9),(9,5)}),"Hi-Z NPOT dimensions preserve ceil grouping");
        var sourceGraph=new ShaderGraphBuilder();check(Refused(()=>ScreenSpaceGlobalIllumination.Trace(sourceGraph,sourceGraph.ColorBuffer("c"),sourceGraph.Depth2D("d"),sourceGraph.NormalBuffer("n"),new(){HiZLevel=3},new(sourceGraph.StorageBuffer("h"),2))),"Hi-Z mismatched level rejected");

        check(Rejected(new(){HierarchicalTraversal=true})&&Rejected(new(){HierarchicalTraversal=true,HiZLevel=6,Steps=32}),"variable-step traversal requires hierarchy and an 8 or 16 point lattice");
        check(trace.Resources.Count(r=>r.Name.StartsWith("hierarchy"))==3,"traversal binds three chosen depth levels within stage storage limits");
        var missing=new ShaderGraphBuilder();check(Refused(()=>ScreenSpaceGlobalIllumination.TraceHierarchical(missing,missing.ColorBuffer("c"),missing.Depth2D("d"),missing.NormalBuffer("n"),new(){HierarchicalTraversal=true,HiZLevel=6},Array.Empty<ShaderScreenDepthLevel>())),"traversal refuses incomplete hierarchy binding");
        check(plan.InspectBuffers().Sum(b=>{var e=b.Extent.Resolve(1920,1080);return (long)e.Width*e.Height*16;})==60824160,"fused six-level traversal and signals fit unchanged 64 MiB numeric budget");

        check(Rejected(new(){OccupiedDepthSkip=true}),"occupied intervals require hierarchical traversal");
        check(trace.Parameters.Any(u=>u.Name=="ssgiDepthSkip"),"occupied interval comparison uniform");
        check(RenderViewShader.RequiresDepthBounds(trace),"occupied interval uses conservative cell corner bounds");
        check(trace.CanonicalJson==ShaderProgram.ParseJson(trace.CanonicalJson).CanonicalJson,"occupied interval graph roundtrip");
        check(Rejected(new(){PrecomputeDepthIntervals=true}),"precomputed intervals require occupied skip");
        check(plan.InspectPasses().Single(p=>p.Id=="gi-hiz-1").Program!.NativeFunctions.Any(f=>f.Name=="screenViewDepthMerge"),"View minmax is precomputed in fused first reduction");
        check(trace.NativeFunctions.Any(f=>f.Name=="screenViewDepthValidate"),"View bounds retain typed hierarchy validation");
        check(plan.InspectPasses().Single(p=>p.Id=="gi-offscreen").HistoryClockUniforms.Length==1,"offscreen phase shares the successful-frame clock");
        check(plan.InspectBuffers().Count(b=>b.Id is "gi-offscreen" or "gi-hybrid")==2,"offscreen irradiance and confidence blend are explicit owned signals");
        check(Rejected(new(){OffscreenStrength=float.NaN})&&Rejected(new(){OffscreenStrength=2}),"offscreen strength bounds rejected before mutation");
        var single=new ScreenGiProxyScene([new(new(0,0,5),1,new(4,2,1))]);var ray=single.TraceRay(Vector3.Zero,Vector3.UnitZ);
        check(ray.Hit&&ray.Distance==4&&ray.Radiance==new Vector3(4,2,1),"world emitter entry agrees with analytic ray sphere distance");
        var blocked=new ScreenGiProxyScene(single.Emitters,[new(new(-1,-1,2),new(1,1,3))]);check(!blocked.TraceRay(Vector3.Zero,Vector3.UnitZ).Hit&&blocked.TraceRay(Vector3.Zero,Vector3.UnitZ,occlusion:false).Hit,"world box blocks an emitter independently of display depth");
        check(!single.TraceRay(Vector3.Zero,Vector3.UnitX).Hit&&!single.TraceRay(new(0,0,5),Vector3.UnitZ).Hit,"misses and emitter interior do not create outgoing light");
        var exported=single.Emitters;exported[0]=new(Vector3.Zero,1,Vector3.Zero);check(single.Emitters[0].Center==new Vector3(0,0,5),"offscreen source owns exported proxy arrays");
        check(Refused(()=>new ScreenGiProxyScene([new(Vector3.Zero,-1,Vector3.One)]))&&Refused(()=>new ScreenGiProxyScene([new(Vector3.Zero,1,new(-1,0,0))])),"invalid emitter radius and energy rejected");
        var mixed=new ShaderGraphBuilder();var ls=Enumerable.Range(0,3).Select(i=>new ShaderScreenDepthLevel(mixed.StorageBuffer("h"+i),6-i*2)).ToArray();
        check(Refused(()=>ScreenSpaceGlobalIllumination.TraceHierarchical(mixed,mixed.ColorBuffer("c"),mixed.Depth2D("d"),mixed.NormalBuffer("n"),new(){HiZLevel=6,HierarchicalTraversal=true,OccupiedDepthSkip=true,PrecomputeDepthIntervals=true},ls)),"device-only hierarchy cannot bind as precomputed View bounds");
        var emitter=new ScreenGiProxyScene([new(new(0,0,5),1,new(4,2,1))]);
        Vector3 Integrate(ScreenGiProxyScene scene,Vector3 n,int phases=64){var sum=Vector3.Zero;for(int p=0;p<phases;p++)for(int i=0;i<8;i++){var sample=scene.SampleEmitter(Vector3.Zero,n,0,i,8,(p+.5f)/phases,azimuthJitter:(float)((p*.61803398875+.17)%1));if(sample.Hit.Hit)sum+=sample.Hit.Radiance*sample.Weight/(8*phases);}return sum;}
        float analyticError=0;foreach(float j in new[]{.001f,.17f,.5f,.999f}){var sum=Vector3.Zero;for(int i=0;i<8;i++){var s=emitter.SampleEmitter(Vector3.Zero,Vector3.UnitZ,0,i,8,j,azimuthJitter:.37f);if(s.Hit.Hit)sum+=s.Hit.Radiance*s.Weight/8;}analyticError=Math.Max(analyticError,Vector3.Distance(sum,new(.16f,.08f,.04f)));}
        check(analyticError<.000002f,"antithetic cone samples preserve analytic unoccluded sphere irradiance at every tested phase");
        var fullWall=new ScreenGiProxyScene(emitter.Emitters,[new(new(-3,-3,2),new(3,3,3))]);check(Integrate(fullWall,Vector3.UnitZ)==Vector3.Zero,"importance samples retain complete opaque occlusion");
        var halfWall=new ScreenGiProxyScene(emitter.Emitters,[new(new(0,-3,2),new(3,3,3))]);check(Vector3.Distance(Integrate(halfWall,Vector3.UnitZ),new(.08f,.04f,.02f))<.002f,"half-disk occlusion retains analytic half energy");
        // Independent surface-area quadrature, not the cone sampler or its PDF.
        Vector3 AreaReference(Vector3 n){double integral=0;const int rows=128,columns=256;for(int y=0;y<rows;y++){double t=(y+.5)*Math.PI/rows;for(int x=0;x<columns;x++){double a=(x+.5)*2*Math.PI/columns;var sn=new Vector3((float)(Math.Sin(t)*Math.Cos(a)),(float)(Math.Sin(t)*Math.Sin(a)),(float)Math.Cos(t));var p=new Vector3(0,0,5)+sn;var d=Vector3.Normalize(p);double scale=Math.Max(0,Vector3.Dot(n,d))*Math.Max(0,Vector3.Dot(sn,-d))/p.LengthSquared()/Math.PI;integral+=scale*Math.Sin(t)*Math.PI/rows*2*Math.PI/columns;}}return new Vector3(4,2,1)*(float)integral;}
        check(Vector3.Distance(AreaReference(Vector3.UnitZ),new(.16f,.08f,.04f))<.0001f,"independent emitter area quadrature matches analytic sphere energy");
        check(Vector3.Distance(Integrate(emitter,Vector3.UnitX,256),AreaReference(Vector3.UnitX))<.0002f,"horizon-clipped cosine response agrees with independent surface quadrature");
        var overlap=new ScreenGiProxyScene([new(new(0,0,5),1,Vector3.One),new(new(0,0,5),1,new(9))]);check(!overlap.SampleEmitter(Vector3.Zero,Vector3.UnitZ,1,0,8,.3f).Hit.Hit&&overlap.SampleEmitter(Vector3.Zero,Vector3.UnitZ,0,0,8,.3f).Hit.Hit,"coincident emitter ownership never double counts nearest radiance");
        check(!emitter.SampleEmitter(new(0,0,5),Vector3.UnitZ,0,0,8,.3f).Hit.Hit&&!new ScreenGiProxyScene(emitter.Emitters,maximumDistance:2).SampleEmitter(Vector3.Zero,Vector3.UnitZ,0,0,8,.3f).Hit.Hit,"importance sampling keeps inside-emitter and maximum-distance exclusion");
        check(Refused(()=>emitter.SampleEmitter(Vector3.Zero,Vector3.UnitZ,0,0,7,.3f))&&Refused(()=>emitter.SampleEmitter(Vector3.Zero,Vector3.UnitZ,0,0,8,float.NaN)),"importance sample budgets and nonfinite jitter reject explicitly");
        var triangle=new ScreenGiMesh([new(-1,-1,5),new(1,-1,5),new(0,1,5)],[0,1,2],new(4,2,1));var ms=new ScreenGiMeshScene([triangle]);
        var mh=ms.TraceRay(Vector3.Zero,Vector3.UnitZ);check(mh.Hit&&mh.Distance==5&&mh.Radiance==new Vector3(4,2,1),"mesh double precision nearest triangle oracle");
        check(ms.TraceRay(new(0,0,10),-Vector3.UnitZ).Hit&&!ms.TraceRay(new(.9f,.9f,0),Vector3.UnitZ).Hit,"two-sided triangles retain openings inside their bounding boxes");
        var black=new ScreenGiMesh(triangle.Positions,triangle.Indices,Vector3.Zero,Matrix4x4.CreateTranslation(0,0,-2));var occluded=new ScreenGiMeshScene([triangle,black]);check(occluded.TraceRay(Vector3.Zero,Vector3.UnitZ).Radiance==Vector3.Zero&&occluded.TraceRay(Vector3.Zero,Vector3.UnitZ,occlusion:false).Radiance==triangle.Radiance,"opaque triangles block mesh radiance with nearest ownership");
        var copy=triangle.Positions;copy[0]=Vector3.Zero;check(triangle.Positions[0]!=Vector3.Zero,"triangle mesh owns source and exported geometry");
        check(Refused(()=>new ScreenGiMesh([Vector3.Zero,Vector3.Zero,Vector3.Zero],[0,1,2],Vector3.One))&&Refused(()=>new ScreenGiMesh(triangle.Positions,[0,1,99],Vector3.One))&&Refused(()=>new ScreenGiMeshScene(Enumerable.Repeat(triangle,129))),"mesh degeneracy indices and capacity reject explicitly");
        check(plan.InspectCubes().Length==1&&plan.InspectPasses().Single(p=>p.Id=="gi-offscreen").Program!.Resources.Any(r=>r.Kind=="textureCube"),"offscreen Cube samples survive portable plan serialization");
        var bind=new RenderAuthoringBuilder();var pprobe=new ScreenGiProbe(Vector3.Zero,8,SurfaceRecipe.ProbeCube(),ScreenGiProbeEncoding.DiffuseIrradianceOverPi);check(new ScreenGiMeshScene([],pprobe).CreateFallback(bind).Samples.Count==1&&pprobe.Encoding==ScreenGiProbeEncoding.DiffuseIrradianceOverPi,"explicit preconvolved probe encoding and probe-only scene");
        check(ms.CreateFallback(new()).BlendMode==ScreenGiOffscreenBlendMode.ResidualConfidence,"legacy mesh fallback retains residual confidence blending");
        check(ms.CreateImportanceFallback(new()).BlendMode==ScreenGiOffscreenBlendMode.DisjointVisibility,"area sampled fallback owns disjoint offscreen paths");
        check(Refused(()=>new ScreenGiMeshScene(Enumerable.Repeat(black,32).Append(triangle)).CreateImportanceFallback(new()))&&Refused(()=>new ScreenGiMeshScene(Enumerable.Repeat(triangle,17)).CreateImportanceFallback(new())),"importance total and emitting triangle limits reject explicitly");
        ShaderProgram ImportanceProgram(ScreenGiMeshScene scene,int rays){var g=new ShaderGraphBuilder();var n=g.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal);var receiver=new ShaderViewSurface(g.Constant(Vector3.Zero,ShaderSemantic.WorldPosition),g.Constant(1f),g.Constant(1f),g.Constant(true));return g.Build("importanceBounds",scene.CreateImportanceFallback(new()).Builder(new(g,receiver,n,n,g.Input<ShaderFloat2>("uv"),g.Constant(0f),rays,.15f)));}
        check(Refused(()=>ImportanceProgram(ms,3)),"split estimator rejects fewer than four rays");
        check(ImportanceProgram(new(Enumerable.Repeat(triangle,16).Concat(Enumerable.Repeat(black,16))),32).NativeFunctions.Length<=32,"32 triangles 16 emitters and 32 rays fit portable graph limits");
        check(Refused(()=>new ScreenGiOffscreenFallback(c=>c.Graph.Constant(Vector4.Zero),null,null,(ScreenGiOffscreenBlendMode)99)),"unknown offscreen blend mode rejects explicitly");
        check(Refused(()=>new ScreenGiProbe(Vector3.Zero,0,SurfaceRecipe.ProbeCube()))&&Refused(()=>new ScreenGiOffscreenFallback(c=>c.Graph.Constant(Vector4.Zero),uniforms:null,samples:new Dictionary<string,RenderAuthoringSample>{{"screen",RenderAuthoringSample.Depth()}})),"invalid influence and reserved sample bindings reject");

    }
}
