using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Live・Console・SDKで共用する保存入口。予算は呼出側が指定し、archive自身から採用しない。</summary>
public static class RenderPipelineArchive
{
    public static bool RequiresBudget(ReadOnlySpan<byte> bytes) => bytes.StartsWith("DPV7"u8) || bytes.StartsWith("TPB3"u8);
    public static DevelopmentPipelinePackage Load(byte[] bytes, long? inputBytes = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var budget = inputBytes is {} n ? PipelineArchiveBudget.FromInputBytes(n) : null;
        if (bytes.AsSpan().StartsWith("TPB"u8)) return LoadProbe(bytes, inputBytes).Package;
        return RequiresBudget(bytes)
            ? DevelopmentPipelinePackage.Load(bytes, budget ?? throw new RenderContractException("DEV_PIPELINE_BUDGET_REQUIRED"))
            : DevelopmentPipelinePackage.Load(bytes);
    }
    public static StaticProbePipelineAsset LoadProbe(byte[] bytes, long? inputBytes = null)
        => bytes.AsSpan().StartsWith("TPB3"u8)
            ? StaticProbePipelineAsset.Load(bytes, PipelineArchiveBudget.FromInputBytes(inputBytes ?? throw new RenderContractException("PROBE_PIPELINE_BUDGET_REQUIRED")))
            : StaticProbePipelineAsset.Load(bytes);

    /// <summary>lengthを割当前に検査し、読込中の増加も拒否する。旧形式には旧512KiBを適用する。</summary>
    public static byte[] Read(string path, long? inputBytes = null)
    {
        using var stream = File.OpenRead(path);
        Span<byte> magic = stackalloc byte[4];
        if (stream.Length < 12) throw new RenderContractException("DEV_PIPELINE_SIZE");
        stream.ReadExactly(magic);
        long limit = RequiresBudget(magic)
            ? (inputBytes ?? throw new RenderContractException("DEV_PIPELINE_BUDGET_REQUIRED")) : DevelopmentPipelinePackage.MaximumBytes;
        if (inputBytes is {} value) _ = PipelineArchiveBudget.FromInputBytes(value);
        if (stream.Length > limit || stream.Length > int.MaxValue) throw new RenderContractException("DEV_PIPELINE_SIZE", $"必要量={stream.Length} byte、読込予算={limit} byte");
        var bytes = new byte[(int)stream.Length]; stream.Position = 0; stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new RenderContractException("DEV_PIPELINE_SIZE");
        _ = Load(bytes, inputBytes); return bytes;
    }
}
