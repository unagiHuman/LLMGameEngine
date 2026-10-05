using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Interactive actual Vulkan before/after view. Presentation animation is separate from Simulation.</summary>
internal sealed unsafe class PipelineDemoWindow:IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint WindowProcedure(nint window,uint message,nuint wParam,nint lParam);
    private static readonly Dictionary<nint,PipelineDemoWindow> Views=[];
    private readonly WindowProcedure procedure=Route;
    private readonly string className="EnginePipelineDemo-"+Guid.NewGuid().ToString("N");
    private readonly nint instance=NativeDemo.Module(null);
    private readonly ForwardShaderPaths paths;
    private readonly RenderPipelineShaderPaths effects;
    private readonly FsrcnnModel? model;
    private readonly Texture2DAsset? texture;
    private readonly string build,output;
    private readonly Stopwatch clock=Stopwatch.StartNew();
    private readonly List<PipelineDemoMode> modes=[];
    private readonly List<PipelineDemoVariant> variants=[];
    private readonly List<nint> children=[];
    private ForwardRenderer? baseline,selected;
    private byte[] before=[],after=[];
    private nint window,label,status;
    private bool registered,disposed,paused;
    private float angle;
    private int mode=4,frames;
    private string? failure;
    public VulkanDeviceInfo? Device{get;private set;}
    public List<ForwardNativeResources> Teardowns{get;}=[];
    private const int ImageY=124,LeftX=16,RightX=560,ImageSize=512;

    internal PipelineDemoWindow(ForwardShaderPaths paths,RenderPipelineShaderPaths effects,FsrcnnModel? model,string build,string output,Texture2DAsset? texture=null)
    {
        this.paths=paths;this.effects=effects;this.model=model;this.build=build;this.output=output;this.texture=texture;
        modes.Add(new("Baseline",new(256,256,256,256),false));
        modes.Add(new("Bloom",new(256,256,256,256,true,.8f,1.8f),false));
        modes.Add(new("Color",new(256,256,256,256,Exposure:.7f,Contrast:1.3f,Saturation:1.65f),false));
        modes.Add(new("FXAA",new(256,256,256,256,Fxaa:true),false));
        modes.Add(new("All effects",new(256,256,256,256,true,.8f,1.8f,.9f,1.15f,1.35f,true),false));
        if(model is not null)modes.Add(new("Neural x2",new(128,128,256,256,true,.8f,1.8f,.9f,1.15f,1.35f,true),true));
        try
        {
            baseline=new(paths,modes[0].Settings,effects with{AuthoredPost=null});Device=baseline.DeviceInfo;
            var input=PipelineDemoScene.Create(build,0,texture);var original=baseline.CapturePipeline(input);
            before=ToBgra(original.ColorRgba);PngCapture.Write(Path.Combine(output,"baseline.png"),original.ColorRgba,256,256);
            // Render the same angle once in each actual mode; release each candidate after its completed fence.
            for(int i=0;i<modes.Count;i++)
            {
                var candidate=NewRenderer(i);
                try
                {
                    var frame=candidate.CapturePipeline(input);
                    string name="mode-"+i;PngCapture.Write(Path.Combine(output,name+".png"),frame.ColorRgba,256,256);
                    variants.Add(new(name,modes[i].Name,modes[i].Settings,Convert.ToHexStringLower(SHA256.HashData(frame.ColorRgba)),frame.ColorRgba.Zip(original.ColorRgba,(a,b)=>a!=b?1:0).Sum(),frame.ModelHash));
                    if(i==mode){var pixels=ToBgra(frame.ColorRgba);selected=candidate;after=pixels;candidate=null!;}
                }
                finally{Release(candidate);}
            }
            NativeDemo.Dpi(-4);
            nint namePointer=Marshal.StringToHGlobalUni(className);
            try
            {
                var wc=new NativeDemo.WindowClass{Procedure=Marshal.GetFunctionPointerForDelegate(procedure),Instance=instance,Background=6,ClassName=namePointer};
                if(NativeDemo.Register(ref wc)==0)throw new InvalidOperationException("Demo window class registration failed.");registered=true;
            }
            finally{Marshal.FreeHGlobal(namePointer);}
            window=NativeDemo.Create(0,className,"LLM Game Engine | Vulkan Effects Demo",0x00ca0000,70,50,1110,778,0,0,instance,0);
            if(window==0)throw new InvalidOperationException("Demo window creation failed.");Views.Add(window,this);
            Child("STATIC","VULKAN EFFECTS — 同じSceneで比較 / 左: 基準、右: 選択中のエフェクト",16,12,1050,24,0);
            for(int i=0;i<modes.Count;i++)Child("BUTTON",(i+1)+"  "+modes[i].Name,16+i*178,44,168,32,100+i);
            Child("STATIC","BEFORE — HDR + Tone mapping",LeftX,92,ImageSize,25,0);
            label=Child("STATIC","",RightX,92,ImageSize,25,0);
            status=Child("STATIC","",16,648,820,40,0);
            Child("BUTTON","Pause / Resume (Space)",844,650,228,32,200);
            Child("STATIC","1–6: 切り替え / Space: 回転を停止して比較 / Esc: 閉じる    ※ 新描画APIの専用デモ",16,702,1050,24,0);
            RefreshLabels();NativeDemo.Show(window,5);NativeDemo.Update(window);NativeDemo.Foreground(window);
            CaptureWindow(Path.Combine(output,"window.png"));WriteState("ready");
        }
        catch{Dispose();throw;}
    }
    private nint Child(string type,string text,int x,int y,int width,int height,int id)
    {
        nint child=NativeDemo.Create(0,type,text,0x50010000,x,y,width,height,window,id,instance,0);
        if(child==0)throw new InvalidOperationException("Demo control creation failed.");children.Add(child);return child;
    }
    private ForwardRenderer NewRenderer(int index)=>new(paths,modes[index].Settings,index==0?effects with{AuthoredPost=null}:effects,modes[index].Neural?model:null);
    private void Release(ForwardRenderer? renderer)
    {
        if(renderer is null)return;renderer.Dispose();var resources=renderer.Resources();Teardowns.Add(resources);
        if(resources.Live!=0||resources.AllocationBytes!=0)throw new InvalidOperationException("Demo GPU resources remain after Dispose.");
    }
    private static byte[] ToBgra(byte[] rgba)
    {
        var bgra=new byte[rgba.Length];for(int i=0;i<rgba.Length;i+=4){bgra[i]=rgba[i+2];bgra[i+1]=rgba[i+1];bgra[i+2]=rgba[i];bgra[i+3]=rgba[i+3];}return bgra;
    }
    private void Select(int next)
    {
        if(next<0||next>=modes.Count||next==mode)return;
        ForwardRenderer? candidate=null;
        try
        {
            candidate=NewRenderer(next);var frame=candidate.CapturePipeline(PipelineDemoScene.Create(build,angle,texture));
            var pixels=ToBgra(frame.ColorRgba);var old=selected;selected=candidate;candidate=null;after=pixels;mode=next;Release(old);failure=null;
        }
        catch(Exception e){failure="切り替え失敗 / 前の表示を保持: "+e.Message;}
        finally{Release(candidate);}
        RefreshLabels();NativeDemo.Invalidate(window,0,0);WriteState("running");
    }
    private void RefreshLabels()
    {
        NativeDemo.Text(label,"AFTER — "+modes[mode].Name+(modes[mode].Neural?" / 128→256":" / 256×256"));
        NativeDemo.Text(status,failure??$"{Device?.Name} | { (paused?"Paused":"Rotating") } | Rendered pairs: {frames}\r\nBloom=bright-pass / Color=exposure, contrast, saturation / FXAA=edge filter");
    }
    private static nint Route(nint hwnd,uint message,nuint wParam,nint lParam)
    {
        if(Views.TryGetValue(hwnd,out var view))
        {
            try
            {
                if(message==0x111){int id=(int)(wParam&0xffff);if(id==200){view.paused=!view.paused;view.RefreshLabels();}else view.Select(id-100);return 0;}
                if(message==0x100){int key=(int)wParam;if(key==27)NativeDemo.Destroy(hwnd);else if(key==32){view.paused=!view.paused;view.RefreshLabels();}else if(key is >=49 and <=54)view.Select(key-49);return 0;}
                if(message==0x0f){nint dc=NativeDemo.BeginPaint(hwnd,out var paint);try{view.Draw(dc);}finally{NativeDemo.EndPaint(hwnd,ref paint);}return 0;}
                if(message==0x318){view.Draw((nint)wParam);return 0;}
                if(message==2){Views.Remove(hwnd);view.window=0;return 0;}
            }
            catch(Exception e){view.failure=e.Message;view.paused=true;view.RefreshLabels();return 0;}
        }
        return NativeDemo.Default(hwnd,message,wParam,lParam);
    }
    private void Draw(nint dc)
    {
        var info=new NativeDemo.BitmapInfo{Size=40,Width=256,Height=-256,Planes=1,Bits=32,ImageBytes=256*256*4};NativeDemo.StretchMode(dc,3);
        fixed(byte* bytes=before)NativeDemo.Stretch(dc,LeftX,ImageY,ImageSize,ImageSize,0,0,256,256,bytes,ref info,0,0xcc0020);
        fixed(byte* bytes=after)NativeDemo.Stretch(dc,RightX,ImageY,ImageSize,ImageSize,0,0,256,256,bytes,ref info,0,0xcc0020);
    }
    internal void Run()
    {
        double previous=clock.Elapsed.TotalSeconds,next=previous;
        while(window!=0)
        {
            while(NativeDemo.Peek(out var message,0,0,0,1)!=0)
            {
                // Handle hotkeys even when a standard button has keyboard focus.
                if(message.Id==0x100&&((int)message.WParam is 27 or 32 or >=49 and <=54)){Route(window,message.Id,message.WParam,message.LParam);continue;}
                NativeDemo.Translate(ref message);NativeDemo.Dispatch(ref message);
            }
            if(window==0)break;
            double now=clock.Elapsed.TotalSeconds;
            if(!paused&&now>=next)
            {
                angle+=(float)Math.Min(now-previous,.1)*.45f;
                try
                {
                    var input=PipelineDemoScene.Create(build,angle,texture);
                    var baseFrame=baseline!.CapturePipeline(input);var effectFrame=selected!.CapturePipeline(input);
                    before=ToBgra(baseFrame.ColorRgba);after=ToBgra(effectFrame.ColorRgba);frames++;
                    if(frames%30==0)RefreshLabels();if(frames==1||frames%150==0)WriteState("running");NativeDemo.Invalidate(window,0,0);
                }
                catch(Exception e){failure="描画を停止 / 最後の画像を保持: "+e.Message;paused=true;RefreshLabels();WriteState("failed");}
                next=clock.Elapsed.TotalSeconds+1.0/30;
                previous=now;
            }
            if(paused)previous=now;Thread.Sleep(1);
        }
        Dispose();WriteState(failure is null?"closed":"failed");
        if(failure is not null)throw new InvalidOperationException(failure);
    }
    private void WriteState(string state)
    {
        NativeDemo.WindowRect(window,out var rect);
        var ready=new PipelineDemoState(state,Environment.ProcessId,window.ToInt64(),window!=0&&NativeDemo.Visible(window)!=0,rect.Left,rect.Top,rect.Right-rect.Left,rect.Bottom-rect.Top,modes[mode].Name,paused,frames,Device,variants.ToArray(),Teardowns.ToArray(),failure);
        File.WriteAllText(Path.Combine(output,"demo-state.json"),JsonSerializer.Serialize(ready,PipelineJson.Default.PipelineDemoState)+"\n");
    }
    private void CaptureWindow(string path)
    {
        // Paint the actual live window and its controls onto a native GDI DC, then package unchanged pixels.
        const int width=1094,height=739;var info=new NativeDemo.BitmapInfo{Size=40,Width=width,Height=-height,Planes=1,Bits=32,ImageBytes=width*height*4};
        nint dc=NativeDemo.CreateDc(0),bitmap=0,old=0;
        try
        {
            if(dc==0)throw new InvalidOperationException("Demo capture DC failed.");bitmap=NativeDemo.CreateBitmap(dc,ref info,0,out nint bits,0,0);
            if(bitmap==0||bits==0)throw new InvalidOperationException("Demo capture bitmap failed.");old=NativeDemo.SelectObject(dc,bitmap);
            NativeDemo.Send(window,0x317,(nuint)dc,0x1c);NativeDemo.Flush();var pixels=new byte[width*height*4];Marshal.Copy(bits,pixels,0,pixels.Length);
            for(int i=0;i<pixels.Length;i+=4){(pixels[i],pixels[i+2])=(pixels[i+2],pixels[i]);pixels[i+3]=255;}
            PngCapture.Write(path,pixels,width,height);
        }
        finally{if(old!=0)NativeDemo.SelectObject(dc,old);if(bitmap!=0)NativeDemo.DeleteObject(bitmap);if(dc!=0)NativeDemo.DeleteDc(dc);}
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        try{if(window!=0)NativeDemo.Destroy(window);}finally
        {
            try{Release(selected);}finally{selected=null;try{Release(baseline);}finally{baseline=null;if(registered){NativeDemo.Unregister(className,instance);registered=false;}}}
        }
        GC.KeepAlive(procedure);
    }
}
internal sealed record PipelineDemoMode(string Name,RenderPipelineSettings Settings,bool Neural);
internal sealed record PipelineDemoVariant(string Image,string Name,RenderPipelineSettings Settings,string ColorSha256,int DifferentChannelsFromBaseline,string? ModelHash);
internal sealed record PipelineDemoState(string Status,int ProcessId,long Window,bool Visible,int X,int Y,int Width,int Height,string Mode,bool Paused,int RenderedPairs,VulkanDeviceInfo? Device,PipelineDemoVariant[] Variants,ForwardNativeResources[] Teardowns,string? Failure);
