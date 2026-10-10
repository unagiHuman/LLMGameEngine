using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal static partial class PhysicsDevelopmentProgram
{
    // A short native-window check of the actual Timer/worker/IPC path.
    private static void FixedLoopSmoke(PhysicsDevelopmentController controller,PhysicsDevelopmentWindow window,string output,int maximumCatchUpSteps,Action<string,bool> check)
    {
        var client=controller.Client;
        check("fixed-loop-initially-paused",client.Reply.RunMode=="paused");
        long initialTick=client.Reply.Tick;
        int hz=DevelopmentOwner.ControlOf(client.Current.State).TickHz;
        window.Click(2);
        check("fixed-loop-play-does-not-step-immediately",client.Reply.RunMode=="playing"&&client.Reply.Tick==initialTick);
        // Simulate one delayed render/UI frame beyond the configured catch-up window.
        Thread.Sleep(TimeSpan.FromSeconds(maximumCatchUpSteps/(double)hz+.05));
        window.PumpFor(TimeSpan.FromMilliseconds(200));
        window.Click(2); // Also accepts Pause while an automatic batch is in flight.
        long pausedTick=client.Reply.Tick;
        check("fixed-loop-delayed-frame-catches-up-with-bounded-batch",pausedTick>initialTick&&window.MaximumAutomaticStepCount==maximumCatchUpSteps);
        check("fixed-loop-excess-wall-time-is-discarded",window.DiscardedPlaySeconds>0);
        check("fixed-loop-pause-drains-current-batch",client.Reply.RunMode=="paused"&&window.AutomaticTicks==pausedTick-initialTick);
        window.PumpFor(TimeSpan.FromMilliseconds(60));
        check("fixed-loop-paused-timer-keeps-tick",client.Reply.Tick==pausedTick);
        window.Click(1);
        check("fixed-loop-manual-step-remains-one-tick",client.Reply.Tick==pausedTick+1&&client.Reply.RunMode=="paused");
        window.Click(5);
        var saved=client.Current.State.ToArray();
        window.Click(2);window.PumpFor(TimeSpan.FromMilliseconds(100));window.Click(2);
        window.Click(6);
        check("fixed-loop-load-keeps-full-paused-checkpoint",saved.AsSpan().SequenceEqual(client.Current.State)&&client.Reply.RunMode=="paused");
        window.PumpFor(TimeSpan.FromMilliseconds(60));
        check("fixed-loop-load-does-not-apply-old-time-debt",client.Reply.Tick==pausedTick+1);
        using var stream=File.Create(Path.Combine(output,"fixed-loop.json"));using var writer=new Utf8JsonWriter(stream,new(){Indented=true});
        writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteNumber("tickHz",hz);writer.WriteNumber("maximumCatchUpSteps",maximumCatchUpSteps);
        writer.WriteNumber("automaticTicks",window.AutomaticTicks);writer.WriteNumber("catchUpFrames",window.CatchUpFrames);writer.WriteNumber("maximumAutomaticStepCount",window.MaximumAutomaticStepCount);
        bool gpuVerified=client.Current.Image.Length>0;
        writer.WriteNumber("discardedWallSeconds",window.DiscardedPlaySeconds);writer.WriteBoolean("gpuVerified",gpuVerified);
        writer.WriteString("scope",$"Native Console Timer/worker/IPC with {(gpuVerified?"Vulkan":"CPU")} capture; one delayed UI frame, Pause, manual Step and Load. This is not a throughput or stable64Hz measurement.");writer.WriteEndObject();
    }
}
