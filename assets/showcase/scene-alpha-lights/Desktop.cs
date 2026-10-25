#if !BROWSER_SCENE_WASM
using System.Numerics;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.AlphaLights;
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
        using var presenter=renderer.CreateWindowPresenter(window.Handle);var demo=new SceneDemo();Vector3 eye=new(6,4,8);float yaw=-.55f,pitch=-.3f;long size=window.SizeRevision;int count=0,moves=0;var cameras=new HashSet<string>();
        while(window.IsOpen)
        {
            var snapshot=window.PumpEvents();if(!window.IsOpen)break;count++;
            if(test)
            {
                if(count==40){eye=new(0,3,-10);yaw=MathF.PI;pitch=-.1f;}if(count==60){yaw=-.55f;pitch=-.3f;}if(count==60)eye=new(16,10,24);if(count==90)eye=new(6,4,8);
                if(count is >=100 and <=115){input.Submit(new(InputSource.Mouse,"test","right",1));input.Submit(new(InputSource.Mouse,"test","dx",5));input.Submit(new(InputSource.Keyboard,"test","w",1));}
                else {input.Release(InputSource.Mouse,"test");input.Release(InputSource.Keyboard,"test");}snapshot=input.TakeSnapshot();
            }
            if(test){if(count==24)demo.CastShadows=false;if(count==25)demo.CastShadows=true;if(count==20)demo.ShowAdditive=false;if(count==21)demo.ShowTransparency=false;if(count==22){demo.ShowTransparency=true;demo.ShowAdditive=true;}}else{if(snapshot["alpha"].Pressed)demo.ShowTransparency=!demo.ShowTransparency;if(snapshot["additive"].Pressed)demo.ShowAdditive=!demo.ShowAdditive;}
            Vector3 before=eye;
            if(snapshot["look"].Active){yaw+=snapshot["look.x"].Value*.003f;pitch=Math.Clamp(pitch-snapshot["look.y"].Value*.003f,-1.3f,1.3f);}
            Vector3 forward=new(MathF.Sin(yaw),0,-MathF.Cos(yaw)),right=new(MathF.Cos(yaw),0,MathF.Sin(yaw));eye+=(forward*snapshot["forward"].Value+right*snapshot["move"].Value+Vector3.UnitY*snapshot["up"].Value)*(.016f*8);
            if(before!=eye)moves++;cameras.Add(eye+"/"+yaw+"/"+pitch);
            if(window.Width<1||window.Height<1){Thread.Sleep(10);continue;}
            if(size!=window.SizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);size=window.SizeRevision;}
            var frame=demo.Frame(eye,yaw,pitch,window.Width/(float)window.Height,test&&count<30?0:count);
            var renderInput=frame.ToForwardFrameInput();
            if(test&&count is >=26 and <=28){var lights=SurfaceRecipe.LightsWithout((RenderLightType)(count-26));renderInput=renderInput with{Scene=renderInput.Scene with{Materials=renderInput.Scene.Materials.Select(m=>RenderSceneTransparency.IsSorted(m.Blend)?m with{ProgramBinding=SurfaceRecipe.AlphaBinding(lighting:lights)}:m).ToArray()}};}
            demo.Web.Update(frame.ToForwardFrameInput().Scene);
            string? capture=test?count switch{10=>"near",20=>"no-additive",21=>"opaque-only",22=>"restored",23=>"rejected",24=>"no-shadow",25=>"shadow-on",26=>"no-directional",27=>"no-point",28=>"no-spot",40=>"reverse",65=>"far",115=>"mouse-move",180=>"final",_=>null}:null;
            if(test&&count==23){bool rejected=false;var f=renderInput;try{renderer.DrawPipeline(f with{Scene=f.Scene with{Camera=f.Scene.Camera with{Exposure=float.NaN}}});}catch(RenderContractException){rejected=true;}if(!rejected)throw new Exception("INVALID_FRAME_ACCEPTED");}
            var shown=presenter.Present(renderInput,capture is not null);
            if(shown.ImageReadbackBytes!=0||shown.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_READBACK");
            if(capture is not null){var diagnostic=presenter.DiagnosticObservation();Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),(int)diagnostic.Width,(int)diagnostic.Height);File.WriteAllText(Path.Combine(output,capture+".json"),demo.Web.FrameJson);using var planeRenderer=package.CreateGpuPresentationRenderer();var planes=planeRenderer.CapturePipelineDevelopment(renderInput);long simultaneousBytes=renderer.Resources().AllocationBytes+planeRenderer.Resources().AllocationBytes;planeRenderer.Dispose();if(planeRenderer.Resources().Live!=0)throw new Exception("DIAGNOSTIC_LEAK");using var pf=File.Create(Path.Combine(output,capture+"-planes.json"));using var pw=new System.Text.Json.Utf8JsonWriter(pf);pw.WriteStartObject();pw.WriteString("depthSha256",Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(planes.Depth.AsSpan()))));pw.WriteString("idSha256",Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(planes.ObjectIds.AsSpan()))));pw.WriteStartArray("objectIds");foreach(uint id in planes.ObjectIds.Distinct().Order())pw.WriteNumberValue(id);pw.WriteEndArray();pw.WriteNumber("draws",planes.DrawCalls);pw.WriteNumber("simultaneousRendererAllocationBytes",simultaneousBytes);pw.WriteString("scope","Independent same-scene 1920x1080 diagnostic renderer; exact same input as the presented image, disposal checked.");pw.WriteEndObject();}
            if(test&&count==180)break;
            if(!test)Thread.Sleep(1);
        }
        presenter.Dispose();renderer.Dispose();var gpu=renderer.Resources();var present=presenter.Resources();
        if(test&&(count!=180||moves<16||cameras.Count<18)||gpu.Live!=0||present.Live!=0||present.NtHandlesOpened!=present.NtHandlesClosed)throw new Exception("SCENE_WINDOW_VERIFICATION");
        using var stream=File.Create(Path.Combine(output,"window.json"));using var w=new System.Text.Json.Utf8JsonWriter(stream);
        w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("presents",present.PresentCount);w.WriteNumber("cameraCount",cameras.Count);w.WriteNumber("movementFrames",moves);w.WriteNumber("rendererCreated",gpu.Created);w.WriteNumber("rendererDestroyed",gpu.Destroyed);w.WriteNumber("presenterCreated",present.Created);w.WriteNumber("presenterDestroyed",present.Destroyed);w.WriteNumber("handlesOpened",present.NtHandlesOpened);w.WriteNumber("handlesClosed",present.NtHandlesClosed);w.WriteNumber("ordinaryReadbacks",0);w.WriteString("alphaPass",alphaInspection.PassId);w.WriteNumber("alphaScratchBytes",alphaInspection.ScratchBytes);w.WriteNumber("alphaOutputBytes",alphaInspection.OutputBytes);w.WriteString("alphaOrdering",alphaInspection.Ordering);w.WriteEndObject();
    }
}
#endif
