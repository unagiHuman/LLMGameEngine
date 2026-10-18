using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Rendering.PipelineProbe;
using Samples.LanternTrail;
namespace Samples.LanternTrail.Windows;

internal static class TrailLifeChecks
{
    internal static void Run(TrailRuntime runtime,TrailWindow window,string output)
    {
        using var activity=window.View.Work("capture");var game=(RiverSpearSession)runtime.Code;
        string save=game.Save(),folder=Path.Combine(output,"life");Directory.CreateDirectory(folder);
        var package=runtime.Package();using var renderer=DevelopmentPipelinePackage.Load(package).CreateGpuPresentationRenderer();
        var records=new List<object>();
        try
        {
            var neutral=new QuantizedAim(0,-350,0);
            for(int i=0;i<=1040;i++)
            {
                if(i==400){var aim=new QuantizedAim(1400,-350,-650);game.PointerTick(aim,new(1,aim));}
                else if(i>0)game.PointerTick(neutral,null);
                if(i%8!=0)continue;
                var frame=runtime.Frame();window.View.Present(frame,"River Spear | observation / world disturbance");
                var image=renderer.CapturePipeline(frame);string name="frame-"+(i/8).ToString("D4")+".png";
                PngCapture.Write(Path.Combine(folder,name),image.ColorRgba,image.OutputWidth,image.OutputHeight);
                records.Add(new{frame.Binding.Tick,name,state=JsonDocument.Parse(game.State()).RootElement.Clone(),colorHash=TrailRuntime.Hash(image.ColorRgba)});
                if(i is 0 or 64 or 136 or 432 or 640)
                {
                    foreach(bool close in new[]{false,true})
                    {
                        var camera=RiverSpearSession.Camera(close);
                        var near=frame with{Scene=frame.Scene with{Camera=camera},ColorUniforms=new Dictionary<string,IReadOnlyDictionary<string,float[]>>{{"water",RiverSurface.Values(game.World,true)},{"reticle",RiverReticle.Values(game.World,camera,game.Ended)}}};
                        var wet=renderer.CapturePipeline(near);
                        var values=RiverSurface.Values(game.World,false);
                        var dry=renderer.CapturePipeline(near with{ColorUniforms=new Dictionary<string,IReadOnlyDictionary<string,float[]>>{{"water",values},{"reticle",RiverReticle.Values(game.World,camera,game.Ended)}}});
                        string label=$"tick-{i}-{(close?"close":"overview")}";
                        PngCapture.Write(Path.Combine(folder,label+"-water.png"),wet.ColorRgba,wet.OutputWidth,wet.OutputHeight);
                        PngCapture.Write(Path.Combine(folder,label+"-clear.png"),dry.ColorRgba,dry.OutputWidth,dry.OutputHeight);
                        if(wet.ColorRgba.SequenceEqual(dry.ColorRgba))throw new InvalidOperationException("WATER_OPTICS_NO_PIXEL_CHANGE");
                    }
                }
            }
            var accepted=runtime.Frame();var before=renderer.CapturePipeline(accepted).ColorRgba;
            var invalid=RiverSurface.Values(game.World,true).ToDictionary(p=>p.Key,p=>p.Value);invalid["clock"]=[float.NaN];
            bool rejected=false;
            try{renderer.DrawPipeline(accepted with{ColorUniforms=new Dictionary<string,IReadOnlyDictionary<string,float[]>>{{"water",invalid}}});}
            catch(RenderContractException){rejected=true;}
            if(!rejected||!renderer.CapturePipeline(accepted).ColorRgba.SequenceEqual(before))throw new InvalidOperationException("FRAME_UNIFORM_REJECT_HOLD");
            File.WriteAllText(Path.Combine(folder,"receipt.json"),JsonSerializer.Serialize(new{packageHash=TrailRuntime.Hash(package),gameBuildHash=TrailRuntime.Hash(File.ReadAllBytes(typeof(SpearWorld).Assembly.Location)),engineBuildHash=TrailRuntime.Hash(File.ReadAllBytes(typeof(ForwardRenderer).Assembly.Location)),gpu=renderer.DeviceInfo.Name,width=1920,height=1080,ticksPerSecond=64,captureEveryTicks=8,historyCount=0,scope="Fixed simulation-time diagnostic sequence, explicit private Capture; not real-time FPS or a human playtest.",invalidFrameRejectedAndImageHeld=rejected,records},TrailRuntime.Json));
        }
        finally{renderer.Dispose();runtime.Teardowns.Add(renderer.Resources());game.Restore(save);}
    }
}
