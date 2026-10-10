using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int RenderHostPublicationApiRun()
    {
        var report=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
        try
        {
            RenderDirectPublicationChecks();RenderDeferredFailureChecks();RenderDeferredQueueCloseChecks();
            RenderDeferredStartupAndLifetimeChecks();RenderOwnedMeshCopyCacheChecks();report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();}
        report.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        return report.Status=="passed"?0:1;
    }
    private static void RenderDirectPublicationChecks()
    {
        int settlements=0,continuationThread=0;RenderThreadDeferredCompletion<int>? pending=null;
        using var lane=new RenderThreadLane<RenderThreadFakeResource>(()=>new(),r=>r.Dispose(),frameCapacity:1);
        for(int i=0;i<64;i++)
        {
            var ticket=new RenderThreadDeferredCompletion<int>(()=>Interlocked.Increment(ref settlements));
            int value=i;bool held=false;
            bool accepted=lane.TryEnqueueDeferredFrame((r,target)=>
            {r.Use("immediate");target.TrySetResult(value);held=!target.Task.IsCompleted;},ticket);
            if(!accepted)throw new RenderContractException("VERIFY_DIRECT_CAPACITY_ONE");
            int result=RenderThreadProbeAwait(ticket.Task);
            if(result!=value||!held||lane.Inspect().ActiveFrames!=0)throw new RenderContractException("VERIFY_DIRECT_EARLY_PUBLICATION");
        }
        Check("publication-capacity-one-immediate",settlements==64,"Immediate results publish after lane capacity is released; await followed by re-submit never loses its only slot.");
        var deferred=new RenderThreadDeferredCompletion<int>(()=>Interlocked.Increment(ref settlements));
        lane.TryEnqueueDeferredFrame((r,target)=>{r.Use("submit");pending=target;},deferred);
        RenderThreadProbeAwait(lane.BarrierAsync());
        Check("publication-pending-not-completed",pending is not null&&!deferred.Task.IsCompleted,"A deferred native result remains pending after its dispatch has retired.");
        var continuation=deferred.Task.ContinueWith(_=>continuationThread=Environment.CurrentManagedThreadId,
            CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        bool observedOnOwner=false;
        RenderThreadProbeAwait(lane.EnqueueControl(r=>
        {r.Use("fake-fence");pending!.TrySetResult(77);observedOnOwner=deferred.Task.IsCompletedSuccessfully&&settlements==65;return true;}));
        Check("publication-owner-direct-without-relay",observedOnOwner&&RenderThreadProbeAwait(deferred.Task)==77,"The fake owner Fence settles admission and publishes the public task inside the same call, without ThreadPool progress.");
        RenderThreadProbeAwait(continuation);
        Check("publication-caller-continuation-not-owner",continuationThread!=0&&continuationThread!=lane.OwnerThreadId,"Public ExecuteSynchronously continuations still cannot run inline on the GPU owner.");
        Check("publication-duplicate-success-ignored",!deferred.TrySetResult(88)&&settlements==65,"Repeated settlement returns false without releasing admission twice.");
    }
    private static void RenderDeferredFailureChecks()
    {
        int settlements=0;
        using var lane=new RenderThreadLane<RenderThreadFakeResource>(()=>new(),r=>r.Dispose());
        var ordinary=new RenderThreadDeferredCompletion<int>(()=>Interlocked.Increment(ref settlements));
        var original=new RenderThreadFakeFailure("ordinary-deferred");
        lane.TryEnqueueDeferredFrame<int>((r,target)=>throw original,ordinary);
        Check("publication-ordinary-fault-settles",ReferenceEquals(RenderThreadProbeFailure(ordinary.Task),original)&&settlements==1,"A synchronous dispatch exception faults its ticket and settles admission once.");
        var unpublished=new RenderThreadDeferredCompletion<int>(()=>Interlocked.Increment(ref settlements));
        lane.TryEnqueueDeferredFrame((r,target)=>{target.TrySetResult(1);throw original;},unpublished);
        Check("publication-fault-overrides-unpublished-result",ReferenceEquals(RenderThreadProbeFailure(unpublished.Task),original)&&settlements==2,"A dispatch failure overrides a requested immediate result before publication.");
        var late=new RenderThreadDeferredCompletion<int>(()=>Interlocked.Increment(ref settlements));
        RenderThreadDeferredCompletion<int>? pending=null;
        lane.TryEnqueueDeferredFrame((r,target)=>pending=target,late);RenderThreadProbeAwait(lane.BarrierAsync());
        RenderThreadProbeAwait(lane.EnqueueControl(r=>{pending!.TrySetException(original);pending.TrySetException(original);return true;}));
        Check("publication-late-fault-exact-once",ReferenceEquals(RenderThreadProbeFailure(late.Task),original)&&settlements==3,"A late native fault and duplicate failure preserve the original exception and release one reservation.");
        var good=new RenderThreadDeferredCompletion<int>(()=>Interlocked.Increment(ref settlements));
        lane.TryEnqueueDeferredFrame((r,target)=>target.TrySetResult(99),good);
        Check("publication-after-ordinary-fault",RenderThreadProbeAwait(good.Task)==99&&settlements==4,"Ordinary pre-submit errors do not terminate the permanent owner.");
    }
    private static void RenderDeferredQueueCloseChecks()
    {
        int settled=0;RenderThreadFakeResource? resource=null;
        using var entered=new ManualResetEventSlim(false);using var release=new ManualResetEventSlim(false);
        var lane=new RenderThreadLane<RenderThreadFakeResource>(()=>resource=new(),r=>r.Dispose());
        try
        {
            var first=new RenderThreadDeferredCompletion<int>(()=>Interlocked.Increment(ref settled));
            var second=new RenderThreadDeferredCompletion<int>(()=>Interlocked.Increment(ref settled));
            lane.TryEnqueueDeferredFrame((r,t)=>{r.Use("first");entered.Set();RenderThreadProbeWait(release);t.TrySetResult(1);},first);
            RenderThreadProbeWait(entered);
            bool next=lane.TryEnqueueDeferredFrame((r,t)=>{r.Use("second");t.TrySetResult(2);},second);
            var rejected=new RenderThreadDeferredCompletion<int>(()=>Interlocked.Increment(ref settled));
            Check("publication-queue-bounded",next&&!lane.TryEnqueueDeferredFrame((r,t)=>t.TrySetResult(3),rejected)&&!rejected.Task.IsCompleted,"Active dispatch and queued dispatch fill lane2; rejection does not execute or settle a supplied ticket.");
            var control=lane.EnqueueControl(r=>r.Use("control"));var close=lane.CloseAsync();
            Check("publication-close-stops-admission",!lane.TryEnqueueDeferredFrame((r,t)=>t.TrySetResult(4),rejected)&&!close.IsCompleted,"Close rejects new work and retains all accepted dispatches.");
            release.Set();RenderThreadProbeAwait(first.Task);RenderThreadProbeAwait(second.Task);RenderThreadProbeAwait(control);RenderThreadProbeAwait(close);
            Check("publication-fifo-close-drain",settled==2&&resource!.Events.SequenceEqual(new[]{"first","second","control"})&&resource.Disposes==1,"Control, accepted results and teardown retain FIFO and owner disposal order.");
        }
        finally{release.Set();lane.Dispose();}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RenderDeferredCapture(RenderThreadLane<RenderThreadFakeResource> lane,out Task<int> result)
    {
        var marker=new object();var weak=new WeakReference(marker);
        var ticket=new RenderThreadDeferredCompletion<int>(()=>GC.KeepAlive(marker),(value,timing)=>{GC.KeepAlive(marker);return value;});
        lane.TryEnqueueDeferredFrame((r,t)=>{GC.KeepAlive(marker);t.TrySetResult(7);},ticket);result=ticket.Task;return weak;
    }
    private static void RenderDeferredStartupAndLifetimeChecks()
    {
        using(var lane=new RenderThreadLane<RenderThreadFakeResource>(()=>new(),r=>r.Dispose()))
        {
            var weak=RenderDeferredCapture(lane,out var result);RenderThreadProbeAwait(result);RenderThreadProbeAwait(lane.BarrierAsync());
            GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
            Check("publication-clears-private-callbacks",!weak.IsAlive&&result.Result==7,"Keeping the public result task does not retain the dispatch, settlement or receipt callback's private capture.");
        }
        int settled=0;using var entered=new ManualResetEventSlim(false);using var release=new ManualResetEventSlim(false);
        var failedLane=new RenderThreadLane<RenderThreadFakeResource>(()=>{entered.Set();RenderThreadProbeWait(release);throw new RenderThreadFakeFailure("startup-publication");});
        try
        {
            RenderThreadProbeWait(entered);
            var first=new RenderThreadDeferredCompletion<int>(()=>Interlocked.Increment(ref settled));
            var second=new RenderThreadDeferredCompletion<int>(()=>Interlocked.Increment(ref settled));
            failedLane.TryEnqueueDeferredFrame((r,t)=>t.TrySetResult(1),first);failedLane.TryEnqueueDeferredFrame((r,t)=>t.TrySetResult(2),second);
            release.Set();var a=RenderThreadProbeFailure(first.Task);var b=RenderThreadProbeFailure(second.Task);
            RenderThreadProbeFailure(failedLane.Completion);
            Check("publication-startup-fault-drains-tickets",a is RenderThreadFakeFailure&&b is RenderThreadFakeFailure&&settled==2,"Factory failure faults both undispatched tickets and settles each admission without a ThreadPool relay.");
        }
        finally{release.Set();RenderThreadProbeTerminalDispose(failedLane);}
    }
}
