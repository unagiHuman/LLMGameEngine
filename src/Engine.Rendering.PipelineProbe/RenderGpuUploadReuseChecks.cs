using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed class UploadReuseTarget(int bytes)
    { internal readonly byte[] Data = new byte[bytes]; }

    internal static void RenderGpuUploadReuseChecks()
    {
        foreach(bool legacy in new[]{false,true})
        {
            RenderGpuUploadSnapshotChecks(legacy);
            RenderGpuUploadFailureChecks(legacy);
            RenderGpuUploadBudgetChecks(legacy);
        }
        RenderGpuUploadAllocationChecks();
    }

    private static void UploadReuseReject(string name,string code,Action action)
    {
        try{action();}
        catch(RenderContractException error)when(error.Code==code){Check(name,true,code);return;}
        throw new RenderContractException("VERIFY_"+name);
    }

    private static void ReplayGpuUploadWrites(RenderGpuUploadStaging<UploadReuseTarget> slot)
    {
        for(int i=slot.RecordedCount;i<slot.Count;i++)
        {
            var write=slot.At(i);
            slot.Read(i).CopyTo(write.Target.Data.AsSpan(checked((int)write.TargetOffset),write.Length));
        }
        slot.Recorded();
    }

    private static void RenderGpuUploadSnapshotChecks(bool legacy)
    {
        string mode=legacy?"legacy":"arena";
        var first=new RenderGpuUploadStaging<UploadReuseTarget>(legacy);
        var second=new RenderGpuUploadStaging<UploadReuseTarget>(legacy);
        var target=new UploadReuseTarget(16);var otherTarget=new UploadReuseTarget(16);
        byte[] source=[1,2,3,4];first.BeginFrame();first.Append(target,0,16,source);source.AsSpan().Fill(99);
        first.Append(target,0,16,[5,6,7,8]);first.Append(target,4,16,[9,10,11,12]);
        Check("upload-"+mode+"-caller-snapshot",first.Read(0).SequenceEqual(new byte[]{1,2,3,4})
            &&first.At(0).SourceOffset==0&&first.At(1).SourceOffset==4&&first.At(2).SourceOffset==8,
            "Append owns each source value immediately and preserves order, independent of the caller buffer.");
        ReplayGpuUploadWrites(first);
        Check("upload-"+mode+"-ordered-overwrite",target.Data.AsSpan(0,8).SequenceEqual(new byte[]{5,6,7,8,9,10,11,12})
            &&first.RecordedCount==3&&first.Count==3,
            "Later writes to the same target range win; recorded snapshots remain owned until the slot completes.");
        first.Append(target,8,16,[13,14,15,16]);ReplayGpuUploadWrites(first);
        Check("upload-"+mode+"-second-record-cursor",first.RecordedCount==4&&first.Count==4
            &&target.Data.AsSpan(8,4).SequenceEqual(new byte[]{13,14,15,16})&&first.Read(0)[0]==1,
            "A later record consumes only newly appended writes without dropping the earlier slot snapshots.");
        byte[] template = new byte[16];
        var mips = new Dictionary<int, uint> { [4] = 3 };
        first.Append(target, 0, 16, template, mips);
        ReplayGpuUploadWrites(first);
        first.MarkSubmitted();second.BeginFrame();second.Append(otherTarget,0,16,[21,22,23,24]);
        mips[4] = 7;
        second.Append(otherTarget, 0, 16, template, mips);
        Check("upload-" + mode + "-mip-snapshots", BitConverter.ToSingle(first.Read(4)[4..]) == 3 &&
            BitConverter.ToSingle(second.Read(1)[4..]) == 7 && BitConverter.ToSingle(template, 4) == 0,
            "Mip overrides are local to the recorded frame and preserve the reusable uniform template.");
        ReplayGpuUploadWrites(second);second.MarkSubmitted();
        Check("upload-"+mode+"-two-pending-private",first.Inspect().Pending&&second.Inspect().Pending
            &&first.Read(0).SequenceEqual(new byte[]{1,2,3,4})&&second.Read(0).SequenceEqual(new byte[]{21,22,23,24}),
            "Two pending GPU slots retain independent CPU snapshots and cannot overwrite each other's payload.");
        UploadReuseReject("upload-"+mode+"-pending-begin","GPU_FRAMES_UPLOAD_STATE",first.BeginFrame);
        UploadReuseReject("upload-"+mode+"-pending-append","GPU_FRAMES_UPLOAD_STATE",
            ()=>first.Append(target,0,16,new byte[4]));
        UploadReuseReject("upload-"+mode+"-pending-abort","GPU_FRAMES_UPLOAD_STATE",first.AbortBeforeSubmit);
        first.CompleteFence();first.BeginFrame();first.Append(target,0,16,[31,32,33,34]);
        Check("upload-"+mode+"-fence-slot-reuse",first.Count==1&&first.ByteCount==4
            &&second.Inspect().Pending&&second.Read(0).SequenceEqual(new byte[]{21,22,23,24})
            &&(legacy?first.Inspect().StorageBytes==4:first.Inspect().Reuses>0),
            "A successful Fence reopens only its own slot and retains arena capacity without modifying the other pending slot.");
        first.AbortBeforeSubmit();second.CompleteFence();
        var before=first.Inspect();first.Clear();second.Clear();var after=first.Inspect();
        Check("upload-"+mode+"-retirement-clear",after.Count==0&&after.Capacity==0&&after.StorageBytes==0
            &&!after.Pending&&!after.Terminal&&after.Appends==before.Appends&&after.CopiedBytes==before.CopiedBytes,
            "Retirement releases byte arrays and target references while retaining cumulative CPU copy counters.");
        UploadReuseReject("upload-"+mode+"-retired-begin","GPU_FRAMES_UPLOAD_STATE",first.BeginFrame);
    }

    private static void RenderGpuUploadFailureChecks(bool legacy)
    {
        string mode=legacy?"legacy":"arena";
        var slot=new RenderGpuUploadStaging<UploadReuseTarget>(legacy);var target=new UploadReuseTarget(16);
        slot.BeginFrame();slot.Append(target,0,16,[1,2,3,4]);slot.AbortBeforeSubmit();slot.BeginFrame();
        slot.Append(target,0,16,[5,6,7,8]);ReplayGpuUploadWrites(slot);
        Check("upload-"+mode+"-unsubmitted-reset",slot.Count==1&&slot.ByteCount==4&&slot.Read(0)[0]==5,
            "A recording failure before native Submit discards private metadata and allows the next recording.");
        slot.FailSubmitted();
        Check("upload-"+mode+"-late-submit-failure-preserves",slot.Inspect().Terminal&&slot.Count==1&&slot.Read(0)[0]==5,
            "Native Submit may succeed before the normal MarkSubmitted call; its failure path seals and retains snapshots.");
        UploadReuseReject("upload-"+mode+"-terminal-reset","GPU_FRAMES_UPLOAD_STATE",slot.BeginFrame);
        UploadReuseReject("upload-"+mode+"-terminal-abort","GPU_FRAMES_UPLOAD_STATE",slot.AbortBeforeSubmit);
        // CPU-only lifecycle model: the renderer supplies actual native retirement proof in
        // production. This explicit final Clear does not claim a native Fence or GPU recovery.
        slot.Clear();
        var submitted=new RenderGpuUploadStaging<UploadReuseTarget>(legacy);submitted.BeginFrame();
        submitted.Append(target,0,16,[9,10,11,12]);ReplayGpuUploadWrites(submitted);submitted.MarkSubmitted();submitted.FailSubmitted();
        Check("upload-"+mode+"-submitted-failure-preserves",submitted.Inspect().Terminal&&submitted.Read(0)[0]==9,
            "A failed completion cannot recycle a submitted slot even when its public ticket has been faulted.");
        submitted.Clear();
        Check("upload-"+mode+"-terminal-teardown-clear",submitted.Inspect().StorageBytes==0&&submitted.Count==0,
            "Only the renderer's safe native teardown clears terminal slot storage.");
    }

    private static void RenderGpuUploadBudgetChecks(bool legacy)
    {
        string mode=legacy?"legacy":"arena";
        var slot=new RenderGpuUploadStaging<UploadReuseTarget>(legacy);var target=new UploadReuseTarget(16);slot.BeginFrame();
        UploadReuseReject("upload-"+mode+"-target-bounds","GPU_BUFFER_BOUNDS",()=>slot.Append(target,16,16,new byte[4]));
        UploadReuseReject("upload-"+mode+"-overflow-offset","GPU_BUFFER_BOUNDS",()=>slot.Append(target,ulong.MaxValue,16,new byte[4]));
        UploadReuseReject("upload-"+mode+"-offset-alignment","GPU_FRAMES_UPLOAD_ALIGNMENT",()=>slot.Append(target,1,16,new byte[4]));
        UploadReuseReject("upload-"+mode+"-length-alignment","GPU_FRAMES_UPLOAD_ALIGNMENT",()=>slot.Append(target,0,16,new byte[3]));
        slot.Append(target,0,16,[]);
        Check("upload-"+mode+"-reject-before-snapshot",slot.Count==0&&slot.ByteCount==0&&slot.Inspect().Appends==0&&slot.Inspect().StorageBytes==0,
            "Invalid bounds/alignment and empty writes do not allocate or enqueue a CPU snapshot.");
        slot.AbortBeforeSubmit();slot.BeginFrame();
        // One real 64 MiB payload exercises the exact byte budget instead of fabricating
        // a count-only acceptance. The target's capacity metadata is enough for this CPU probe.
        var maximum=new byte[RenderGpuUploadStaging<UploadReuseTarget>.MaximumFrameBytes];
        slot.Append(target,0,(ulong)maximum.Length,maximum);slot.Recorded();
        UploadReuseReject("upload-"+mode+"-64mib-budget","GPU_FRAMES_UPLOAD_BUDGET",
            ()=>slot.Append(target,0,(ulong)maximum.Length,new byte[4]));
        Check("upload-"+mode+"-budget-cumulative-across-record",slot.ByteCount==maximum.Length&&slot.Count==1
            &&slot.Inspect().CopiedBytes==maximum.Length,
            "Recording a prefix does not reset the frame byte budget; excess is rejected before snapshot storage or copy.");
        slot.AbortBeforeSubmit();slot.Clear();
    }

    private static void RenderGpuUploadAllocationChecks()
    {
        var target=new UploadReuseTarget(16);byte[] source=[1,2,3,4];
        var arena=new RenderGpuUploadStaging<UploadReuseTarget>(false);
        void Frame()
        {
            arena.BeginFrame();for(int i=0;i<4;i++)arena.Append(target,(ulong)i*4,16,source);
            arena.Recorded();arena.MarkSubmitted();arena.CompleteFence();
        }
        Frame();var cold=arena.Inspect();long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<128;i++)Frame();long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        var warm=arena.Inspect();
        Check("upload-arena-warm-no-per-write-allocation",allocated==0&&warm.Growths==cold.Growths
            &&warm.Appends-cold.Appends==512&&warm.Reuses-cold.Reuses==512&&warm.Capacity==cold.Capacity,
            "After capacity warmup, 128 frames reuse byte storage and struct metadata without allocating a snapshot array per Write.");
        string? ownerError=null;var other=new Thread(()=>
        {try{arena.Inspect();}catch(RenderContractException error){ownerError=error.Code;}});
        other.Start();if(!other.Join(TimeSpan.FromSeconds(10)))throw new TimeoutException("VERIFY_UPLOAD_OWNER_TIMEOUT");
        Check("upload-arena-owner-required",ownerError=="RENDER_THREAD","Only the permanent owner may read or change slot storage.");
        arena.Clear();
    }
}
