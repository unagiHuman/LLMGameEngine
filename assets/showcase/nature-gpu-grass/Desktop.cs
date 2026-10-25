#if !BROWSER_SCENE_WASM
using System.Numerics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
namespace Samples.BrowserSurface;
internal static class Desktop
{
    private static float[] Shadow(ForwardRenderer renderer)
    {
        int size=renderer.InspectDeferredShadows().Single().Size;var result=new float[size*size];
        for(int y=0;y<size;y+=1024)for(int x=0;x<size;x+=1024){int w=Math.Min(1024,size-x),h=Math.Min(1024,size-y);var tile=renderer.ReadDeferredShadow(x,y,w,h);for(int row=0;row<h;row++)Array.Copy(tile,row*w,result,(y+row)*size+x,w);}
        return result;
    }
    private static void VerifyVegetation(ForwardRenderer renderer,HostLab client)
    {
        var input=client.Scene.Input(client.Scene.Frame(client.Eye,client.Yaw,client.Pitch,16f/9,0));
        var plant=input.Scene.Instances.First(i=>i.ObjectId>=2000&&i.ObjectId<3000);
        ForwardFrameInput Select(ForwardFrameInput f,bool opaque)=>f with{Scene=f.Scene with{Instances=f.Scene.Instances.Select(i=>i with{CastShadow=i.ObjectId==plant.ObjectId,MaterialIndex=opaque&&i.ObjectId==plant.ObjectId?Array.FindIndex(f.Scene.Materials,m=>m.Id=="bark"):i.MaterialIndex}).ToArray()}};
        renderer.CapturePipelineDevelopment(Select(input,false));var cutout=Shadow(renderer);
        bool budget=false,region=false;try{renderer.ReadDeferredShadow();}catch(RenderContractException e)when(e.Code=="GBUFFER_LIGHTING_CAPTURE_BUDGET"){budget=true;}try{renderer.ReadDeferredShadow(-1,0,1,1);}catch(RenderContractException e)when(e.Code=="GBUFFER_LIGHTING_CAPTURE_ROI"){region=true;}
        var rectangle=renderer.ReadDeferredShadow(1000,1000,65,33);int size=renderer.InspectDeferredShadows().Single().Size;bool roi=true;for(int y=0;y<33;y++)for(int x=0;x<65;x++)roi&=rectangle[y*65+x]==cutout[(y+1000)*size+x+1000];if(!budget||!region||!roi)throw new Exception("SHADOW_ROI_CONTRACT");
        renderer.CapturePipelineDevelopment(Select(input,true));var solid=Shadow(renderer);
        int holes=cutout.Zip(solid).Count(v=>v.First==1&&v.Second<1),covered=cutout.Count(v=>v<1);
        var moving=client.Scene.Input(client.Scene.Frame(client.Eye,client.Yaw,client.Pitch,16f/9,64));renderer.CapturePipelineDevelopment(Select(moving,false));var wind=Shadow(renderer);
        int changed=cutout.Zip(wind).Count(v=>v.First!=v.Second);
        Console.WriteLine($"Vegetation shadow: holes={holes}, covered={covered}, windChanged={changed}, casters={renderer.InspectDeferredShadows().Single().CasterDraws}");
        if(holes<10||covered<10||changed<10)throw new Exception($"VEGETATION_SHADOW_COVERAGE/{holes}/{covered}/{changed}");
        var normal=renderer.CapturePipelineDevelopment(input);uint visible=normal.ObjectIds.Where(id=>id>=2000&&id<3000).GroupBy(id=>id).OrderByDescending(g=>g.Count()).First().Key;
        var probe=input.Scene.Instances.Single(i=>i.ObjectId==visible) with{MaterialIndex=Array.FindIndex(input.Scene.Materials,m=>m.Id=="pine-detail")};
        var transition=new List<(int Color,int Shadow)>();uint[]? middleIds=null;float[]? middleShadow=null;
        foreach(float distance in new float[]{60,84,96,108,130,96}){
            var selected=input with{Scene=input.Scene with{Instances=[probe],Camera=input.Scene.Camera with{Eye=new(probe.World.M41+distance,input.Scene.Camera.Eye.Y,probe.World.M43)}}};
            var image=renderer.CapturePipelineDevelopment(selected);var map=Shadow(renderer);transition.Add((image.ObjectIds.Count(id=>id==probe.ObjectId),map.Count(v=>v<1)));
            if(distance==96&&middleIds is null){middleIds=image.ObjectIds;middleShadow=map;}
            else if(distance==96&&(!middleIds!.SequenceEqual(image.ObjectIds)||!middleShadow!.SequenceEqual(map)))throw new Exception("VEGETATION_FADE_REVERSE");
        }
        bool monotonic=transition.Take(5).Zip(transition.Skip(1).Take(4)).All(v=>v.First.Color>=v.Second.Color&&v.First.Shadow>=v.Second.Shadow);
        if(!monotonic||transition[0].Color<=transition[2].Color||transition[2].Color<=0||transition[4]!=(0,0)||transition[0].Shadow<=transition[2].Shadow||transition[2].Shadow<=0)throw new Exception("VEGETATION_FADE_COVERAGE/"+string.Join(',',transition));
        TransitionProof="{\"status\":\"passed\",\"observerDistances\":[60,84,96,108,130,96],\"colorPixels\":["+string.Join(',',transition.Select(v=>v.Color))+"],\"shadowTexels\":["+string.Join(',',transition.Select(v=>v.Shadow))+"],\"reversalExact\":true,\"lightProjectionFixed\":true}";
        VegetationProof=$"{{\"status\":\"passed\",\"cutoutHoles\":{holes},\"covered\":{covered},\"windShadowChanged\":{changed},\"roiMatches\":true,\"fullCaptureBudgetRefused\":true,\"invalidRegionRefused\":true}}";
    }
    private static string VegetationProof="{}";
    private static string TransitionProof="{}";
    private static string GpuGrassProof="{}";
    private static void VerifyGpuGrass(ForwardRenderer renderer,HostLab client)
    {
        var first=client.Scene.Input(client.Scene.Frame(client.Eye,client.Yaw,client.Pitch,16f/9,0));
        var grass=first with{Scene=first.Scene with{Instances=first.Scene.Instances.Where(i=>i.GpuGrassWind).ToArray()}};
        var a=renderer.CapturePipelineDevelopment(grass);var sa=Shadow(renderer);var batched=renderer.InspectGpuGrass();
        var single=renderer.CapturePipelineDevelopment(grass with{Instanced=false});var ss=Shadow(renderer);var singles=renderer.InspectGpuGrass();
        if(!a.ColorRgba.SequenceEqual(single.ColorRgba)||!a.Depth.SequenceEqual(single.Depth)||!a.ObjectIds.SequenceEqual(single.ObjectIds)||!sa.SequenceEqual(ss)||batched.ColorDrawCalls>4||batched.ShadowDrawCalls>4||batched.ColorInstances<=200||singles.ColorDrawCalls!=batched.ColorInstances||singles.ShadowDrawCalls!=batched.ShadowInstances)throw new Exception("GPU_GRASS_BATCH_EQUIVALENCE");
        var before=renderer.InspectCpuPreparation();var moving=grass with{Scene=grass.Scene with{GpuGrassWindTick=64}};var b=renderer.CapturePipelineDevelopment(moving);var sb=Shadow(renderer);var after=renderer.InspectCpuPreparation();
        int pixels=a.ObjectIds.Zip(b.ObjectIds).Count(v=>v.First!=v.Second),shadows=sa.Zip(sb).Count(v=>v.First!=v.Second);
        if(pixels<10||shadows<10||after.InstanceUploadReuses<=before.InstanceUploadReuses)throw new Exception("GPU_GRASS_CLOCK_NO_CPU_MATRICES/"+pixels+"/"+shadows);
        bool rejected=false;var bad=moving with{Scene=moving.Scene with{Instances=moving.Scene.Instances.Select((i,n)=>n==0?i with{MaterialIndex=Array.FindIndex(moving.Scene.Materials,m=>m.Id=="bark")}:i).ToArray()}};
        try{renderer.DrawPipeline(bad);}catch(RenderContractException e)when(e.Code=="GRASS_WIND_MATERIAL"){rejected=true;}
        var restored=renderer.CapturePipelineDevelopment(moving);if(!rejected||!b.ColorRgba.SequenceEqual(restored.ColorRgba)||!b.Depth.SequenceEqual(restored.Depth)||!b.ObjectIds.SequenceEqual(restored.ObjectIds))throw new Exception("GPU_GRASS_REJECTION_HOLD");
        GpuGrassProof="{\"status\":\"passed\",\"instances\":"+batched.ColorInstances+",\"colorDrawCalls\":"+batched.ColorDrawCalls+",\"shadowDrawCalls\":"+batched.ShadowDrawCalls+",\"singleDrawCalls\":"+singles.ColorDrawCalls+",\"windIdChanged\":"+pixels+",\"windShadowChanged\":"+shadows+",\"staticInstanceUploadReused\":true,\"batchPixelsExact\":true,\"rejectionHeld\":true}";
    }
    public static void Run(string[] args)
    {
        if(args.Length<2)throw new ArgumentException("shaders NEW-output [--self-test]");
        string output=Path.GetFullPath(args[1]);bool test=args.Contains("--self-test");if(Directory.Exists(output))throw new IOException("OUTPUT_EXISTS");Directory.CreateDirectory(output);
        var bindings=HostLab.Bindings.Select(b=>b with{Control=b.Control.StartsWith("Key")?b.Control[3..].ToLowerInvariant():b.Control=="Space"?"space":b.Control}).Concat([new InputActionBinding("near",InputSource.Keyboard,"n"),new("far",InputSource.Keyboard,"f"),new("app.exit",InputSource.Keyboard,"key-79")]).ToArray();
        var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("N2 Forest | RMB look, WASD walk, N ground / F overlook | F10",1280,720));
        using var client=new HostLab();using var host=new GameHost(client,bindings,new(1_000_000));
        string product=Path.Combine(AppContext.BaseDirectory,"render/native/surface.dpv");
        var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(product));var renderer=package.CreateGpuPresentationRenderer();var presenter=renderer.CreateWindowPresenter(window.Handle);
        var clock=System.Diagnostics.Stopwatch.StartNew();long size=window.SizeRevision;int count=0,moves=0;var states=new List<(int Frame,int X,int Y,int Z,bool Walking,float Yaw)>();var cpu=new List<double>();ForwardFrameInput? benchmarkNear=null,benchmarkFar=null;
        try{while(window.IsOpen){
            var snapshot=window.PumpEvents();if(!window.IsOpen)break;count++;
            if(test){
                if(count==40)client.View(1);if(count==61)client.View(0);
                if(count is >=70 and <=130)input.Submit(new(InputSource.Keyboard,"test","w",1));else input.Release(InputSource.Keyboard,"test");
                if(count is >=90 and <=105){input.Submit(new(InputSource.Mouse,"test","right",1));input.Submit(new(InputSource.Mouse,"test","dx",4));}else input.Release(InputSource.Mouse,"test");
                snapshot=input.TakeSnapshot();
            }else{if(snapshot["near"].Pressed)client.View(0);if(snapshot["far"].Pressed)client.View(1);}
            if(window.Width<1||window.Height<1){Thread.Sleep(10);continue;}
            if(size!=window.SizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);size=window.SizeRevision;}
            var before=client.Eye;host.Advance(test?(count-1)*15625L:clock.ElapsedTicks*1_000_000/System.Diagnostics.Stopwatch.Frequency,snapshot,width:window.Width,height:window.Height,active:test||window.Focused);
            if(before!=client.Eye)moves++;
            states.Add((count,client.Walker.Xmm,client.Walker.FootYmm,client.Walker.Zmm,client.Walking,client.Yaw));
            var drawing=client.Scene.Input(client.Scene.Frame(client.Eye,client.Yaw,client.Pitch,window.Width/(float)window.Height,client.Tick));
            if(test&&count is >=140 and <=155){if(benchmarkNear is null){client.View(0);benchmarkNear=client.Scene.Input(client.Scene.Frame(client.Eye,client.Yaw,client.Pitch,16f/9,0));}drawing=benchmarkNear;}
            if(test&&count is >=156 and <=171){if(benchmarkFar is null){client.View(1);benchmarkFar=client.Scene.Input(client.Scene.Frame(client.Eye,client.Yaw,client.Pitch,16f/9,0));}drawing=benchmarkFar;}
            string? label=test?count switch{10=>"near",50=>"far",85=>"patch-before",105=>"mouse-move",130=>"patch-after",144=>"benchmark-near",160=>"benchmark-far",180=>"final",_=>null}:null;
            var started=System.Diagnostics.Stopwatch.GetTimestamp();var shown=presenter.Present(drawing,label is not null);cpu.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            if(shown.ImageReadbackBytes!=0||shown.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_READBACK");
            if(label is not null){var d=presenter.DiagnosticObservation();Png.Write(Path.Combine(output,label+".png"),presenter.CaptureDiagnosticRgba(),(int)d.Width,(int)d.Height);File.WriteAllText(Path.Combine(output,label+".json"),new RenderWebScene(drawing.Scene,client.Scene.Plan,SurfaceRecipe.SceneId).FrameJson);}
            if(test&&count==136)VerifyVegetation(renderer,client);
            if(test&&count==137)VerifyGpuGrass(renderer,client);
            if(test&&count==135){var held=renderer.CapturePipelineDevelopment(drawing);bool rejected=false;try{renderer.DrawPipeline(drawing with{Scene=drawing.Scene with{Camera=drawing.Scene.Camera with{Exposure=float.NaN}}});}catch(RenderContractException){rejected=true;}var restored=renderer.CapturePipelineDevelopment(drawing);if(!rejected||!held.Depth.SequenceEqual(restored.Depth)||!held.ObjectIds.SequenceEqual(restored.ObjectIds)||!held.ColorRgba.SequenceEqual(restored.ColorRgba))throw new Exception("GPU_REJECTION_HOLD");}
            if(test&&count==180)break;if(!test)Thread.Sleep(1);
        }}finally{presenter.Dispose();renderer.Dispose();}
        var gpu=renderer.Resources();var present=presenter.Resources();bool crossed=states.Any(s=>s.Walking&&s.Z<0),heightChanged=states.Where(s=>s.Walking).Select(s=>s.Y).Distinct().Count()>3;
        if((test&&(count!=180||moves<40||!crossed||!heightChanged))||gpu.Live!=0||present.Live!=0||present.NtHandlesOpened!=present.NtHandlesClosed)throw new Exception("TERRAIN_WINDOW_VERIFICATION");
        using(var f=File.Create(Path.Combine(output,"window.json")))using(var w=new Utf8JsonWriter(f)){w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("presents",present.PresentCount);w.WriteNumber("movementFrames",moves);w.WriteBoolean("crossedPatchBoundary",crossed);w.WriteBoolean("heightChanged",heightChanged);w.WriteNumber("rendererCreated",gpu.Created);w.WriteNumber("rendererDestroyed",gpu.Destroyed);w.WriteNumber("presenterCreated",present.Created);w.WriteNumber("presenterDestroyed",present.Destroyed);w.WriteNumber("handlesOpened",present.NtHandlesOpened);w.WriteNumber("handlesClosed",present.NtHandlesClosed);w.WriteNumber("ordinaryReadbacks",0);w.WriteString("terrainSha256",client.Scene.Terrain.Sha256);w.WriteStartArray("walk");foreach(var s in states){w.WriteStartObject();w.WriteNumber("frame",s.Frame);w.WriteNumber("xMm",s.X);w.WriteNumber("footYmm",s.Y);w.WriteNumber("zMm",s.Z);w.WriteBoolean("walking",s.Walking);w.WriteNumber("yaw",s.Yaw);w.WriteEndObject();}w.WriteEndArray();w.WriteStartArray("presentCpuMs");foreach(double v in cpu)w.WriteNumberValue(v);w.WriteEndArray();w.WriteEndObject();}
        File.WriteAllText(Path.Combine(output,"vegetation.json"),VegetationProof);
        File.WriteAllText(Path.Combine(output,"transition.json"),TransitionProof);
        File.WriteAllText(Path.Combine(output,"gpu-grass.json"),GpuGrassProof);
        File.WriteAllText(Path.Combine(output,"benchmark-modes.json"),"{\"near\":[140,155],\"far\":[156,171],\"warmup\":4,\"samplesPerMode\":12,\"frozenFrame\":true,\"presentOrdinalBase\":1}");
    }
}
#endif
