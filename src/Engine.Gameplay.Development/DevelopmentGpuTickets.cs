using System.Diagnostics;
using System.Text.Json;

namespace Engine.Gameplay.Development;

public sealed partial class DevelopmentServer
{
    private sealed record PendingGpuFrame(DevGpuSubmission Submission,DevPreviewState View,IDevGpuFrameTicket Ticket);
    private readonly Queue<PendingGpuFrame> gpuPendingFrames=[];
    private readonly HashSet<(Guid Connection,int Slot,long Sequence)> gpuDeliveredFrames=[];
    private long gpuTicketSequence;
    private int OutstandingGpuFrames=>gpuPendingFrames.Count+gpuDeliveredFrames.Count;

    private static (Guid Connection,int Slot,long Sequence) SharedFrameIdentity(string json)
    {
        using var document=JsonDocument.Parse(json);var value=document.RootElement;
        return(value.GetProperty("connectionId").GetGuid(),value.GetProperty("slot").GetInt32(),value.GetProperty("sequence").GetInt64());
    }
    private void ConsumeGpuRelease(IDevGpuPresentationProvider provider,string json)
    {
        var identity=SharedFrameIdentity(json);
        provider.ReleaseGpuFrame(json); // Exact connection/slot/sequence validation is authoritative at the owner.
        gpuDeliveredFrames.Remove(identity); // An ordinary synchronous frame need not be in this bounded async ledger.
    }

    private DevGpuReply ExecuteGpuTicket(DevRequest request,DevPreviewState before,Stopwatch clock,bool releaseConsumed)
    {
        if(assets is not IDevAsyncGpuPresentationProvider{GpuFrameCapacity:2} provider)throw new GameException("DEV_GPU_ASYNC_UNSUPPORTED");
        DevGpuSubmission? submission=null;DevGpuCompletion? completion=null;
        if(request.Action=="gpuSubmit")
        {
            if(gpuConnection is null)throw new GameException("DEV_GPU_NOT_CONNECTED");
            if(OutstandingGpuFrames>=2)throw new GameException("DEV_GPU_FRAME_CAPACITY");
            var prepared=session.PreparePreviewTicks(request.TickCount!.Value);
            var context=new DevPreviewCaptureContext(runId,generation,Environment.ProcessId,request.Sequence,gpuFrameSequence+1,build.BuildHash,source.SourceScopeSha256);
            // Authoring/packet freeze executes on this authoritative Runner thread. Queue
            // admission is the last reversible boundary; a later GPU failure is terminal,
            // never a fabricated rollback of already accepted Simulation inputs.
            long submittedAt=Stopwatch.GetTimestamp();
            if(!provider.TrySubmitGpu(context,prepared.View,prepared.Scene,out var ticket))throw new GameException("DEV_GPU_FRAME_CAPACITY");
            if(ticket is null)throw new InvalidOperationException("DEV_GPU_TICKET_MISSING_AFTER_ADMISSION");
            try{session.CommitPreview(prepared);}catch(Exception error){throw new InvalidOperationException("DEV_GPU_SIMULATION_COMMIT_AFTER_ADMISSION",error);}
            gpuFrameSequence++;
            submission=new(checked(++gpuTicketSequence),request.Sequence,gpuFrameSequence,prepared.AdvancedTicks,submittedAt,Stopwatch.Frequency);
            gpuPendingFrames.Enqueue(new(submission,prepared.View,ticket));
        }
        else if(request.Action=="gpuComplete")
        {
            if(!gpuPendingFrames.TryPeek(out var oldest)||oldest.Submission.TicketId!=request.GpuFrameTicket)throw new GameException("DEV_GPU_TICKET_FIFO");
            if(oldest.Ticket.IsCompleted||request.GpuWaitForCompletion==true)
            {
                try
                {
                    var frame=oldest.Ticket.Complete();var item=oldest.Submission;
                    ValidateGpuFrame(frame,new(runId,generation,Environment.ProcessId,item.SubmitSequence,item.FrameSequence,build.BuildHash,source.SourceScopeSha256),oldest.View);
                    if(!gpuDeliveredFrames.Add(SharedFrameIdentity(frame.SharedFrameJson)))throw new GameException("DEV_GPU_DUPLICATE_COMPLETION");
                    completion=new(item,oldest.View,frame,Stopwatch.GetTimestamp());gpuPendingFrames.Dequeue();
                }
                catch(Exception error){throw new InvalidOperationException("DEV_GPU_COMPLETION_TERMINAL",error);}
            }
        }
        else if(request.Action!="gpuRelease")throw new GameException("DEV_IPC_ACTION");
        clock.Stop();
        return SaveGpu(new(1,request.Sequence,runId,generation,Environment.ProcessId,"ok",null,build.BuildHash,source.SourceScopeSha256,before.GameStateSha256,
            session.PreviewState(),null,null,[new(request.Action,clock.Elapsed.TotalMilliseconds,"Bounded submit/complete metadata; Simulation is scheduled on the Runner and completed State/Frame remain paired",submission?.AdvancedTicks??0)],releaseConsumed)
            {Submission=submission,Completion=completion,PendingFrames=gpuPendingFrames.Count,OutstandingFrames=OutstandingGpuFrames,
                ConsumedReleaseJson=releaseConsumed?request.GpuReleaseJson:null});
    }
}
