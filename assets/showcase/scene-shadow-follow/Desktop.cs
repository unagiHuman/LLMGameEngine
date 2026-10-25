#if !BROWSER_SCENE_WASM
using System.Numerics;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.ShadowFollow;
internal static class Desktop
{
    public static void Run(string[] args)
    {
        if(args.Length is <2 or >3)throw new Exception("shaders new-output [--self-test]");
        string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);bool test=args.Length==3&&args[2]=="--self-test";
        if(Directory.Exists(output))throw new Exception("OUTPUT_EXISTS");Directory.CreateDirectory(output);
        InputActionBinding[] bindings=[new("forward",InputSource.Keyboard,"w"),new("forward",InputSource.Keyboard,"s",Polarity:-1),new("move",InputSource.Keyboard,"d"),new("move",InputSource.Keyboard,"a",Polarity:-1),new("up",InputSource.Keyboard,"e"),new("up",InputSource.Keyboard,"q",Polarity:-1),new("look",InputSource.Mouse,"right"),new("look.x",InputSource.Mouse,"dx",InputActionMode.Delta,-10000,10000),new("look.y",InputSource.Mouse,"dy",InputActionMode.Delta,-10000,10000),new("alpha",InputSource.Keyboard,"t"),new("additive",InputSource.Keyboard,"g"),new("app.exit",InputSource.Keyboard,"key-79")];
        var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("G7 Alpha / Additive | RMB + WASD/QE | T alpha / G glow | F10",1280,720));
        var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"render/native/surface.dpv")));
        using var renderer=package.CreateGpuPresentationRenderer();
        var alphaInspection=renderer.InspectSortedAlphaLayer()??throw new Exception("DEFERRED_ALPHA_PASS_MISSING");
        using var presenter=renderer.CreateWindowPresenter(window.Handle);var demo=new SceneDemo(){FollowShadows=true};Vector3 eye=new(6,4,8);float yaw=-.55f,pitch=-.3f;long size=window.SizeRevision;int count=0,moves=0;var cameras=new HashSet<string>();
        while(window.IsOpen)
        {
            var snapshot=window.PumpEvents();if(!window.IsOpen)break;count++;
            if(test)
            {
                if(count==40){eye=new(0,3,-10);yaw=MathF.PI;pitch=-.1f;}if(count==60){yaw=-.55f;pitch=-.3f;}if(count==60)eye=new(16,10,24);if(count==90)eye=new(6,4,8);
                if(count is >=100 and <=115){input.Submit(new(InputSource.Mouse,"test","right",1));input.Submit(new(InputSource.Mouse,"test","dx",5));input.Submit(new(InputSource.Keyboard,"test","w",1));}
                else {input.Release(InputSource.Mouse,"test");input.Release(InputSource.Keyboard,"test");}snapshot=input.TakeSnapshot();
            }
            if(test){if(count==29)demo.CascadeBoundary=1;if(count==30)demo.CascadeBoundary=2;if(count==31)demo.CascadeBoundary=0;if(count==24)demo.CastShadows=false;if(count==25)demo.CastShadows=true;if(count==20)demo.ShowAdditive=false;if(count==21)demo.ShowTransparency=false;if(count==22){demo.ShowTransparency=true;demo.ShowAdditive=true;}}else{if(snapshot["alpha"].Pressed)demo.ShowTransparency=!demo.ShowTransparency;if(snapshot["additive"].Pressed)demo.ShowAdditive=!demo.ShowAdditive;}
            Vector3 before=eye;
            if(snapshot["look"].Active){yaw+=snapshot["look.x"].Value*.003f;pitch=Math.Clamp(pitch-snapshot["look.y"].Value*.003f,-1.3f,1.3f);}
            Vector3 forward=new(MathF.Sin(yaw),0,-MathF.Cos(yaw)),right=new(MathF.Cos(yaw),0,MathF.Sin(yaw));eye+=(forward*snapshot["forward"].Value+right*snapshot["move"].Value+Vector3.UnitY*snapshot["up"].Value)*(.016f*8);
            if(before!=eye)moves++;cameras.Add(eye+"/"+yaw+"/"+pitch);
            if(window.Width<1||window.Height<1){Thread.Sleep(10);continue;}
            if(size!=window.SizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);size=window.SizeRevision;}
            var frame=demo.Frame(eye,yaw,pitch,window.Width/(float)window.Height,test&&count<35?0:count);
            var renderInput=frame.ToForwardFrameInput();
            if(test&&count is >=26 and <=28){var lights=SurfaceRecipe.LightsWithout((RenderLightType)(count-26));renderInput=renderInput with{Scene=renderInput.Scene with{Materials=renderInput.Scene.Materials.Select(m=>RenderSceneTransparency.IsSorted(m.Blend)?m with{ProgramBinding=SurfaceRecipe.AlphaBinding(lighting:lights).WithShadows(new Dictionary<string,RenderDirectionalShadow>{{"sunShadow",demo.ShadowValues!}})}:m).ToArray()}};}
            demo.Web.Update(frame.ToForwardFrameInput().Scene,demo.ShadowValues!);renderer.SetDirectionalShadowValues(demo.ShadowValues!,renderInput);
            string? capture=test?count switch{10=>"near",20=>"no-additive",21=>"opaque-only",22=>"restored",23=>"rejected",24=>"no-shadow",25=>"shadow-on",26=>"no-directional",27=>"no-point",28=>"no-spot",29=>"cascade-boundary-a",30=>"cascade-boundary-b",40=>"reverse",65=>"far",115=>"mouse-move",180=>"final",_=>null}:null;
            if(test&&count==18)VerifyCascadeGpu(package,new SceneDemo(){FollowShadows=false}.Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput(),output);
            if(test&&count==23){bool rejected=false;var f=renderInput;try{renderer.DrawPipeline(f with{Scene=f.Scene with{Camera=f.Scene.Camera with{Exposure=float.NaN}}});}catch(RenderContractException){rejected=true;}if(!rejected)throw new Exception("INVALID_FRAME_ACCEPTED");}
            var shown=presenter.Present(renderInput,capture is not null);
            if(shown.ImageReadbackBytes!=0||shown.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_READBACK");
            if(capture is not null){var diagnostic=presenter.DiagnosticObservation();Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),(int)diagnostic.Width,(int)diagnostic.Height);File.WriteAllText(Path.Combine(output,capture+".json"),demo.Web.FrameJson);using var planeRenderer=package.CreateGpuPresentationRenderer();planeRenderer.SetDirectionalShadowValues(demo.ShadowValues!,renderInput);var planes=planeRenderer.CapturePipelineDevelopment(renderInput);long simultaneousBytes=renderer.Resources().AllocationBytes+planeRenderer.Resources().AllocationBytes;planeRenderer.Dispose();if(planeRenderer.Resources().Live!=0)throw new Exception("DIAGNOSTIC_LEAK");using var pf=File.Create(Path.Combine(output,capture+"-planes.json"));using var pw=new System.Text.Json.Utf8JsonWriter(pf);pw.WriteStartObject();pw.WriteString("depthSha256",Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(planes.Depth.AsSpan()))));pw.WriteString("idSha256",Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(planes.ObjectIds.AsSpan()))));pw.WriteStartArray("objectIds");foreach(uint id in planes.ObjectIds.Distinct().Order())pw.WriteNumberValue(id);pw.WriteEndArray();pw.WriteNumber("draws",planes.DrawCalls);pw.WriteNumber("simultaneousRendererAllocationBytes",simultaneousBytes);pw.WriteString("scope","Independent same-scene 1920x1080 diagnostic renderer; exact same input as the presented image, disposal checked.");pw.WriteEndObject();}
            if(test&&count==180)break;
            if(!test)Thread.Sleep(1);
        }
        presenter.Dispose();renderer.Dispose();var gpu=renderer.Resources();var present=presenter.Resources();
        if(test&&(count!=180||moves<16||cameras.Count<18)||gpu.Live!=0||present.Live!=0||present.NtHandlesOpened!=present.NtHandlesClosed)throw new Exception("SCENE_WINDOW_VERIFICATION");
        using var stream=File.Create(Path.Combine(output,"window.json"));using var w=new System.Text.Json.Utf8JsonWriter(stream);
        w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("presents",present.PresentCount);w.WriteNumber("cameraCount",cameras.Count);w.WriteNumber("movementFrames",moves);w.WriteNumber("rendererCreated",gpu.Created);w.WriteNumber("rendererDestroyed",gpu.Destroyed);w.WriteNumber("presenterCreated",present.Created);w.WriteNumber("presenterDestroyed",present.Destroyed);w.WriteNumber("handlesOpened",present.NtHandlesOpened);w.WriteNumber("handlesClosed",present.NtHandlesClosed);w.WriteNumber("ordinaryReadbacks",0);w.WriteString("alphaPass",alphaInspection.PassId);w.WriteNumber("alphaScratchBytes",alphaInspection.ScratchBytes);w.WriteNumber("alphaOutputBytes",alphaInspection.OutputBytes);w.WriteString("alphaOrdering",alphaInspection.Ordering);w.WriteEndObject();
    }
    internal static void VerifyCascadeGpu(DevelopmentPipelinePackage package,ForwardFrameInput input,string output)
    {
        using var r=package.CreateRenderer();
        ForwardFrameInput Candidate(uint? only,bool shadow)=>input with{Scene=input.Scene with{
            Materials=input.Scene.Materials.Select((m,index)=>RenderSceneTransparency.IsSorted(m.Blend)?m with{BaseColorLinear=m.BaseColorLinear with{W=only is null||input.Scene.Instances.Any(i=>i.ObjectId==only&&i.MaterialIndex==index)?m.BaseColorLinear.W:0}}:m).ToArray(),
            Instances=input.Scene.Instances.Select(i=>i with{CastShadow=i.CastShadow&&shadow}).ToArray()}};
        float[] Read(ForwardFrameInput f){r.CapturePipeline(f);return r.ReadPipelineTensor("user-color-alpha");}
        var basis=Read(input);var opaqueOn=Read(Candidate(0,true));var opaqueOff=Read(Candidate(0,false));var received=new Dictionary<string,int>();
        foreach(uint id in new uint[]{7,5,6}){var on=Read(Candidate(id,true));var off=Read(Candidate(id,false));int pixels=0;for(int i=0;i<on.Length;i+=4){float a=0,b=0;for(int c=0;c<3;c++){a=Math.Max(a,Math.Abs(on[i+c]-off[i+c]));b=Math.Max(b,Math.Abs(opaqueOn[i+c]-opaqueOff[i+c]));}if(a>1e-4f&&b<1e-6f)pixels++;}if(pixels<=4)throw new Exception("CASCADE_RECEIVER_MISSING_"+id+":"+pixels);received.Add(id==7?"glow":id==5?"red":"cyan",pixels);}
        var follow=new SceneDemo(){FollowShadows=true};var n=follow.Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput();r.SetDirectionalShadowValues(follow.ShadowValues!,n);Read(n);var nearMaps=Enumerable.Range(0,3).Select(i=>r.ReadDeferredShadow(i)).ToArray();long allocation=r.Resources().AllocationBytes;
        var f=follow.Frame(new(16,10,24),-.55f,-.3f,16f/9,0).ToForwardFrameInput();r.SetDirectionalShadowValues(follow.ShadowValues!,f);var farHdr=Read(f);var changedMaps=Enumerable.Range(0,3).Select(i=>r.ReadDeferredShadow(i).Zip(nearMaps[i]).Count(p=>p.First!=p.Second)).ToArray();
        if(changedMaps.Any(v=>v<=4)||r.Resources().AllocationBytes!=allocation)throw new Exception("FOLLOW_MAP_OR_ALLOCATION");bool layoutRejected=false;try{r.SetDirectionalShadowValues(follow.ShadowValues!.WithFilter(RenderShadowFilter.Nearest),f);}catch(RenderContractException){layoutRejected=true;}
        if(!layoutRejected||!farHdr.SequenceEqual(Read(f)))throw new Exception("FOLLOW_REJECTION_CHANGED");r.SetDirectionalShadowValues(SurfaceRecipe.Shadow(),input);
        if(!basis.SequenceEqual(Read(input)))throw new Exception("CASCADE_RESTORE_CHANGED");VerifyReceiverPlaneGpu(r,output);r.Dispose();if(r.Resources().Live!=0)throw new Exception("CASCADE_GPU_LEAK");
        using var file=File.Create(Path.Combine(output,"cascade-gpu.json"));using var writer=new System.Text.Json.Utf8JsonWriter(file);
        writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteStartObject("receiverPixels");foreach(var item in received)writer.WriteNumber(item.Key,item.Value);writer.WriteEndObject();writer.WriteStartArray("cameraMovedMapPixels");foreach(int pixels in changedMaps)writer.WriteNumberValue(pixels);writer.WriteEndArray();writer.WriteBoolean("refitResourcesHeld",true);writer.WriteBoolean("layoutRejectionHeld",layoutRejected);writer.WriteBoolean("opaqueBackgroundUnchanged",true);writer.WriteBoolean("restoredHdrExact",true);writer.WriteNumber("gpuLive",0);writer.WriteEndObject();
    }

    private static void VerifyReceiverPlaneGpu(ForwardRenderer r,string output)
    {
        var poses=new[]{new Vector3(6,4,8),new Vector3(16,10,24),new Vector3(5,4,6)};
        using var file=File.Create(Path.Combine(output,"shadow-quality.json"));using var w=new System.Text.Json.Utf8JsonWriter(file);
        w.WriteStartObject();w.WriteString("status","passed");w.WriteStartArray("poses");
        for(int pose=0;pose<poses.Length;pose++)
        {
            var demo=new SceneDemo(){FollowShadows=true,ShowTransparency=false};var input=demo.Frame(poses[pose],-.55f,-.3f,16f/9,0).ToForwardFrameInput();
            ForwardFrameInput Casters(int mode)=>input with{Scene=input.Scene with{Instances=input.Scene.Instances.Select(i=>i with{CastShadow=mode==1?i.ObjectId==4:mode==2&&i.CastShadow}).ToArray()}};
            r.SetDirectionalShadowValues(demo.ShadowValues!,input);r.CapturePipeline(Casters(0));var clear=r.ReadPipelineTensor("user-color-alpha");
            var floor=r.CapturePipelineDevelopment(Casters(1));var self=r.ReadPipelineTensor("user-color-alpha");
            r.CapturePipeline(Casters(2));var cast=r.ReadPipelineTensor("user-color-alpha");
            int floorPixels=0,acne=0,shadow=0,contact=0;float maxSelf=0;
            Vector2 Project(Vector3 position){var v=Vector4.Transform(new Vector4(position,1),input.Scene.Camera.ViewProjection);return new((v.X/v.W*.5f+.5f)*floor.Width,(v.Y/v.W*.5f+.5f)*floor.Height);}
            var contacts=new[]{Project(Vector3.Zero),Project(new(3,0,0))};
            for(int p=0;p<floor.ObjectIds.Length;p++)if(floor.ObjectIds[p]==4)
            {
                floorPixels++;float a=0,b=0;for(int c=0;c<3;c++){a=Math.Max(a,Math.Abs(clear[p*4+c]-self[p*4+c]));b=Math.Max(b,clear[p*4+c]-cast[p*4+c]);}
                maxSelf=Math.Max(maxSelf,a);if(a>1e-4f)acne++;if(b>1e-3f){shadow++;var pixel=new Vector2(p%floor.Width+.5f,p/floor.Width+.5f);if(contacts.Any(v=>Vector2.Distance(v,pixel)<3))contact++;}
            }
            if(floorPixels<100||acne>floorPixels/1000||shadow<4||contact<1)throw new Exception($"RECEIVER_PLANE_QUALITY_{pose}:floor={floorPixels},acne={acne},shadow={shadow},contact={contact},max={maxSelf}");
            w.WriteStartObject();w.WriteString("pose",pose==0?"near":pose==1?"far":"moved");w.WriteNumber("floorPixels",floorPixels);w.WriteNumber("selfShadowPixels",acne);w.WriteNumber("maxSelfShadowHdrDelta",maxSelf);w.WriteNumber("castShadowPixels",shadow);w.WriteNumber("contactShadowPixels",contact);w.WriteEndObject();
        }
        w.WriteEndArray();w.WriteEndObject();
    }

}
#endif
