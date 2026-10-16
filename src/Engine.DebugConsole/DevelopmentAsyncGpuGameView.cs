using System.Diagnostics;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

internal sealed partial class DevelopmentGameViewHost
{
    private readonly Queue<Action> gpuControls=[];
    private bool executingGpuControl;
    private bool AsyncGpu=>config.GpuDisplay&&Controller.Client.AsyncGpuFrames;
    private bool NeedsGpuControlDrain=>Controller.Client.OutstandingGpuFrames>0||Controller.Client.PendingGpuRelease is not null
        ||gpuPresenter?.Observation().PendingPresentCount>0;
    private void QueueGpuControl(Action action,bool stopClock)
    {
        if(gpuControls.Count>=32)throw new GameException("DEV_GPU_CONTROL_CAPACITY");
        if(stopClock){realtime.Stop();resumeClock=playing;}
        gpuControls.Enqueue(action);
    }
    private bool DeferGpuControl(Func<Task> action,bool automatic,Action? completed)
    {
        if(!AsyncGpu||executingGpuControl)return false;
        if(pending is null&&!NeedsGpuControlDrain&&gpuControls.Count==0)return false;
        QueueGpuControl(()=>BeginNow(action,automatic,completed),!automatic);return true;
    }
    // Runs on the UI owner. Wire requests stay serial; Submit only waits for admission,
    // leaving the Runner able to author a second owned Scene while the GPU works.
    private bool PollAsyncGpu()
    {
        if(!AsyncGpu||pending is not null)return false;
        var client=Controller.Client;
        if(gpuControls.Count>0||!playing)
        {
            if(client.PendingGpuFrames>0){BeginNow(async()=>await client.CompleteGpuFrame(true),true);return true;}
            if(client.GpuReply?.Frame is{} completed&&completed.Key.FrameSequence>lastPresentedGpu)PublishGpu();
            DrainGpuPresents();
            if(client.PendingGpuRelease is not null){BeginNow(client.FlushGpuReleases,true);return true;}
            if(client.OutstandingGpuFrames>0)throw new GameException("DEV_GPU_COMPLETED_FRAME_RELEASE_REQUIRED");
            if(gpuControls.TryDequeue(out var control))
            {executingGpuControl=true;try{control();}finally{executingGpuControl=false;}return true;}
            return false;
        }
        var view=client.ScheduledView;
        if(automaticTicks&&view.RunMode=="playing"&&view.Game.Phase=="playing")
        {
            var loop=OfferPlaybackSteps(view);
            int ticks=Math.Min(loop.PendingStepCount,DevelopmentSession.MaximumAdvanceTicks);
            if(ticks>0&&client.OutstandingGpuFrames<2)
            {
                long epoch=fixedClockEpoch,before=view.Game.Tick,simulationEpoch=view.SimEpoch;
                // Admission authenticates the newly scheduled numeric Tick delta.
                // GPU completion/presentation and the existing FIFO stay unchanged.
                BeginNow(async()=>await client.SubmitGpuFrame(ticks),true,
                    ()=>CompletePlaybackSteps(loop,epoch,before,ticks,simulationEpoch,client.ScheduledView));return true;
            }
        }
        if(client.PendingGpuFrames>0)
        {
            // The wire Task can wait without blocking the UI owner. Avoid repeated
            // readiness polling/State logging once available CPU work is admitted.
            BeginNow(async()=>await client.CompleteGpuFrame(true),true);return true;
        }
        if(client.PendingGpuFrames==0&&client.PendingGpuRelease is not null)
        {BeginNow(client.FlushGpuReleases,true);return true;}
        return false;
    }
    private void DrainAsyncGpuForClose()
    {
        if(!AsyncGpu||Controller.Client.Exited)return;
        // A final wire completion may already have dequeued the last ticket while
        // Dispose waited for pending. Its completed Frame still needs one Present/Release.
        if(Controller.Client.GpuReply?.Frame is{} frame&&frame.Key.FrameSequence>lastPresentedGpu)PublishGpu();
        while(Controller.Client.PendingGpuFrames>0)
        {Controller.Client.CompleteGpuFrame(true).GetAwaiter().GetResult();PublishGpu();}
        DrainGpuPresents();Controller.Client.FlushGpuReleases().GetAwaiter().GetResult();
        if(Controller.Client.OutstandingGpuFrames!=0)throw new GameException("DEV_GPU_COMPLETED_FRAME_RELEASE_REQUIRED");
    }
    internal void SubmitAsyncGpuForProbe(int ticks)
    {if(!AsyncGpu)throw new GameException("DEV_GPU_ASYNC_UNSUPPORTED");Controller.Client.SubmitGpuFrame(ticks).GetAwaiter().GetResult();}
    internal bool CompleteAsyncGpuForProbe(bool wait=true)
    {
        var reply=Controller.Client.CompleteGpuFrame(wait).GetAwaiter().GetResult();
        if(reply.Completion is null)return false;Publish();return true;
    }
    internal void SetAutomaticTicksForProbe(bool enabled)=>automaticTicks=enabled;
}
