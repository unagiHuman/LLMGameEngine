using System.Globalization;
using System.Runtime.InteropServices;
using System.Numerics;
using System.Text.Json;
using Engine.Rendering.PipelineProbe;
using Samples.LanternTrail;

namespace Samples.LanternTrail.Windows;
internal static class SpearGpuChecks
{
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd,out NativeDemo.Rect rect);
    internal static void Run(TrailRuntime runtime,TrailWindow window,string output)
    {
        var game=(RiverSpearSession)runtime.Code;var results=new List<object>();string status="failed";string? failure=null;
        void Check(bool ok,string name){results.Add(new{name,passed=ok});if(!ok)throw new InvalidOperationException(name);}
        nint hwnd=(nint)long.Parse(window.View.Window.ImageHandle,NumberStyles.HexNumber);
        nint Position(Vector3 p){GetClientRect(hwnd,out var rect);var v=Vector4.Transform(new Vector4(p,1),RiverSpearSession.Camera().ViewProjection);int x=(int)MathF.Round((v.X/v.W+1)*rect.Right/2),y=(int)MathF.Round((v.Y/v.W+1)*rect.Bottom/2);return (nint)((y<<16)|(x&65535));}
        try
        {
            window.Draw();string initial=game.Save();
            runtime.Capture("overview",native1080:true);runtime.Capture("close",close:true,native1080:true);
            var frame=runtime.Frame();
            for(int i=0;i<24;i++)window.View.Present(frame with{Scene=frame.Scene with{Camera=RiverSpearSession.Camera(i/23f)}},"River Spear | Camera continuity diagnostic");
            window.Draw();
            var point=Position(game.World.FishStates[0].Position.Metres);
            // Down/up in one consumer batch, then move the pointer elsewhere before the next Draw.
            NativeDemo.Send(hwnd,0x201,1,point);NativeDemo.Send(hwnd,0x202,0,point);NativeDemo.Send(hwnd,0x200,0,Position(new(2,-.35f,2)));
            window.Draw();window.Advance();Check(game.World.Shots==1&&game.World.LastSequence==1,"short native click queues one press-time aim despite later mouse movement");
            for(int i=0;i<42;i++){window.Advance();window.Draw();}
            Check(game.World.Count==1,"native mouse aimed leading thrust lands a moving fish");
            game.Restore(initial);
            window.Apply(new(100,"pause",ExpectedRevision:runtime.Revision));
            NativeDemo.Send(hwnd,0x201,1,point);NativeDemo.Send(hwnd,0x202,0,point);window.Draw();window.Apply(new(101,"resume",ExpectedRevision:runtime.Revision));window.Advance();
            Check(game.World.Shots==0,"click while paused is discarded before resume");
            NativeDemo.Send(hwnd,0x201,1,point);NativeDemo.Send(hwnd,0x201,1,point);window.Draw();window.Advance();
            for(int i=0;i<45;i++){window.Advance();window.Draw();}
            Check(game.World.Shots==1,"held native primary button never auto-fires");NativeDemo.Send(hwnd,0x202,0,point);
            game.Restore(initial);var tape=CodeGameScenarios.Build(game.GameId,new string('a',64));
            foreach(var action in tape.Actions!){game.PointerTick(action.Aim,action.Primary);window.Draw();}
            Check(game.Save()==tape.Save&&game.World.Won,"shared Windows GPU host replays the same observed-state catch tape");
            runtime.Capture("victory",native1080:true);
            game.Restore(initial);TrailLifeChecks.Run(runtime,window,output);Check(true,"paired water/clear near/far and continuous feeding/fright sequence; invalid frame holds prior pixels");
            Check(window.View.OrdinaryMappedBytes==0&&window.View.ConsumerImageBytes==0,"normal presentation transfers zero CPU image bytes");
            File.WriteAllText(Path.Combine(output,"inspect.json"),JsonSerializer.Serialize(runtime.Inspect(),TrailRuntime.Json));status="passed";
        }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(e);}
        finally
        {
            window.Dispose();runtime.Dispose();var view=window.View;
            bool reclaimed=view.Consumer is {Live:0,AllocationBytes:0}&&view.Producers.Concat(runtime.Teardowns).All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed);
            results.Add(new{name="producer and consumer resources reclaimed",passed=reclaimed});if(!reclaimed){status="failed";failure??="RESOURCES_REMAIN";}
            File.WriteAllText(Path.Combine(output,"spear-gpu-report.json"),JsonSerializer.Serialize(new{status,failure,results,view.OrdinaryFrames,view.OrdinaryMappedBytes,view.ConsumerImageBytes},TrailRuntime.Json));
        }
        if(status!="passed")throw new InvalidOperationException(failure);
    }
}
