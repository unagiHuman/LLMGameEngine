using System.Numerics;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ForwardDefaultFxaaRun(string shaders,string fxaa,string output)
    {
        Directory.CreateDirectory(output);string S(string name)=>Path.Combine(shaders,name);
        var paths=new ForwardShaderPaths(S("forward.vert.spv"),S("forward.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("forward.frag.spv.reflection.json"))
            {OverlayShaders=new(S("ui-overlay.vert.spv"),S("ui-overlay.frag.spv"))};
        var overlay=new UiCanvas(256,256).AddPanel(new(200,10,30,20),new(1,0,0,1)).Build();
        var input=Input(Hash("forward-fxaa"u8)) with{Ui=[new(.07f,.11f,.12f,.10f,new Vector4(.2f,.7f,.4f,1))],Overlay=overlay};
        ForwardFrameCapture off,on;var log=new StringBuilder();
        using(var renderer=ForwardRenderer.CreateDefault(paths))
        {
            try{off=renderer.Capture(input);var repeat=renderer.Capture(input);Check("forward-fxaa-off-repeat",off.ColorRgba.SequenceEqual(repeat.ColorRgba),"Existing default output is stable without opt-in.");
                bool rejected=false;ForwardNativeResources? failed=null;
                try{using var invalid=ForwardRenderer.CreateDefault(paths with{DefaultFxaaCompute=S("effects.comp.spv")});}
                catch(RenderContractException e){rejected=e.Code=="FORWARD_FXAA_SHADER_UNSUPPORTED";failed=e.Data["RendererCandidateTeardown"] as ForwardNativeResources;}
                Check("forward-fxaa-bad-shader-old-hold",rejected&&failed is {Live:0,AllocationBytes:0}&&renderer.Capture(input).ColorRgba.SequenceEqual(off.ColorRgba),"Wrong fixed shader is rejected, its candidate is reclaimed, and the old renderer remains unchanged.");
                log.AppendLine("device="+renderer.DeviceInfo.Name);foreach(var t in repeat.PassTimings)log.AppendLine($"off {t.PassId} gpuMs={t.GpuMilliseconds} cpuRecordMs={t.CpuRecordMilliseconds}");}
            finally{renderer.Dispose();var r=renderer.Resources();log.AppendLine($"off live={r.Live} allocation={r.AllocationBytes}");Check("forward-fxaa-off-release",r.Live==0&&r.AllocationBytes==0,"Default owner fully released.");}
        }
        using(var renderer=ForwardRenderer.CreateDefault(paths with{DefaultFxaaCompute=fxaa}))
        {
            try{on=renderer.Capture(input);var repeat=renderer.Capture(input);Check("forward-fxaa-on-repeat",on.ColorRgba.SequenceEqual(repeat.ColorRgba),"Same scene and opt-in are stable.");
                Check("forward-fxaa-graph",repeat.Graph.Passes.Any(p=>p.Id=="forward-fxaa-pass")&&repeat.Graph.Passes.Any(p=>p.Id=="forward-fxaa-copy")&&repeat.ExecutedBarriers.Length==repeat.Graph.Barriers.Length,"The actual compute and copy dependencies are in the executable graph.");
                foreach(var t in repeat.PassTimings)log.AppendLine($"on {t.PassId} gpuMs={t.GpuMilliseconds} cpuRecordMs={t.CpuRecordMilliseconds}");}
            finally{renderer.Dispose();var r=renderer.Resources();log.AppendLine($"on live={r.Live} allocation={r.AllocationBytes}");Check("forward-fxaa-on-release",r.Live==0&&r.AllocationBytes==0,"FXAA owner fully released.");}
        }
        int changed=off.ColorRgba.Zip(on.ColorRgba,(a,b)=>a!=b).Count(v=>v);log.AppendLine("changedChannels="+changed);
        Check("forward-fxaa-image-and-metadata",changed>0&&off.Depth.SequenceEqual(on.Depth)&&off.ObjectIds.SequenceEqual(on.ObjectIds)&&off.Binding==on.Binding,"Only color filtering changes; depth, object IDs and binding remain unchanged.");
        bool overlaySame=true;for(int y=14;y<26;y++)for(int x=204;x<226;x++)for(int c=0;c<4;c++)overlaySame &= off.ColorRgba[(y*256+x)*4+c]==on.ColorRgba[(y*256+x)*4+c];
        Check("forward-fxaa-overlay-after",overlaySame,"The same opaque image overlay is applied after filtering in both modes.");
        PngCapture.Write(Path.Combine(output,"off.png"),off.ColorRgba,off.Width,off.Height);PngCapture.Write(Path.Combine(output,"on.png"),on.ColorRgba,on.Width,on.Height);
        nint window=NativeDemo.Create(0,"STATIC","Forward FXAA verification",0x10cf0000,0,0,960,540,0,0,NativeDemo.Module(null),0);
        if(window==0)throw new InvalidOperationException("FORWARD_FXAA_WINDOW_CREATE");
        try{
            NativeDemo.Show(window,5);NativeDemo.Update(window);
            using var renderer=ForwardRenderer.CreateDefault(paths with{DefaultFxaaCompute=fxaa},gpuPresentation:true);
            try{
                using(var presenter=renderer.CreateWindowPresenter(window)){
                    presenter.Present(input with{Overlay=null},captureDiagnostic:true);
                    var displayed=presenter.CaptureDiagnosticRgba();var observation=presenter.DiagnosticObservation();
                    Check("forward-fxaa-present",displayed.Length>0&&observation.Captures>0,"The opt-in Forward output was presented and diagnostic pixels came from the presenter.");
                    PngCapture.Write(Path.Combine(output,"present.png"),displayed,(int)observation.Width,(int)observation.Height);
                }
            }finally{renderer.Dispose();var resources=renderer.Resources();Check("forward-fxaa-present-release",resources.Live==0&&resources.AllocationBytes==0,"Presented FXAA owner fully released.");}
        }finally{NativeDemo.Destroy(window);}
        File.WriteAllText(Path.Combine(output,"measurements.txt"),log.ToString());return 0;
    }
}
