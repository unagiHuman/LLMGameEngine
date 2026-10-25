using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>保存、展開、各file、一時コピーの別予算。外部入力の要求値で読込側の予算を増やさない。</summary>
public sealed record PipelineArchiveBudget
{
    public long SavedBytes { get; }
    public long ExpandedBytes { get; }
    public long FileBytes { get; }
    public long WorkingBytes { get; }
    public PipelineArchiveBudget(long savedBytes,long expandedBytes,long fileBytes,long workingBytes)
    {
        if(savedBytes<80||expandedBytes<12||fileBytes<20||savedBytes>int.MaxValue||expandedBytes>int.MaxValue||fileBytes>expandedBytes||workingBytes<expandedBytes)
            throw new RenderContractException("DEV_PIPELINE_BUDGET_POLICY");
        SavedBytes=savedBytes;ExpandedBytes=expandedBytes;FileBytes=fileBytes;WorkingBytes=workingBytes;
    }
    public static PipelineArchiveBudget FromInputBytes(long bytes) => new(bytes,bytes,bytes,checked(bytes*12));
    internal void Check(long saved,long expanded,long file,long working)
    {
        if(saved<0||expanded<0||file<0||working<0||saved>SavedBytes||expanded>ExpandedBytes||file>FileBytes||working>WorkingBytes)
            throw new RenderContractException("DEV_PIPELINE_BUDGET_EXCEEDED", $"必要量/予算(byte): 保存={saved}/{SavedBytes}、展開={expanded}/{ExpandedBytes}、file={file}/{FileBytes}、作業={working}/{WorkingBytes}");
    }
    /// <summary>base64とJSON文字列の保守的な見積り。親checkpoint/wireの既存上限は維持する。</summary>
    public static long EstimateCheckpointBytes(long archiveBytes,long otherJsonBytes=0)
    {
        if(archiveBytes<0||otherJsonBytes<0)throw new RenderContractException("DEV_PIPELINE_CHECKPOINT_SIZE");
        return checked(((archiveBytes+2)/3)*4*6+otherJsonBytes+2);
    }
    public static void ValidateCheckpoint(long archiveBytes,long otherJsonBytes,long parentMaximumBytes)
    {if(EstimateCheckpointBytes(archiveBytes,otherJsonBytes)>parentMaximumBytes)throw new RenderContractException("DEV_PIPELINE_CHECKPOINT_BUDGET");}
}
