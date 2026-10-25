using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Union of guard failures over a stream, not necessarily the reasons at the first invalid vertex.</summary>
[Flags]
public enum RenderGeometryFailureReason : uint
{
    None = 0,
    NonFiniteVertex = 1,
    InvalidNormal = 2,
    PositionOutsideBounds = 4,
    InvalidWorldGridExtent = 8,
    WorldGridUvMismatch = 16
}

/// <summary>The existing sixteen-byte receipt. A legacy guard leaves the fourth word at UINT_MAX;
/// newer guards atomically clear reason bits there. No additional readback or binding is required.</summary>
public readonly record struct RenderGeometryGuardReceipt(bool Invalid, uint StreamIndex, uint FirstInvalidVertex,
    RenderGeometryFailureReason Reasons)
{
    public const uint KnownReasonMask = 31;
    public bool HasReasonDetails => Reasons != RenderGeometryFailureReason.None;

    public static RenderGeometryGuardReceipt Decode(ReadOnlySpan<uint> words, uint expectedStream, ulong vertexCount)
    {
        if (words.Length != 4 || words[0] > 1 || (~words[3] & ~KnownReasonMask) != 0
            || words[0] == 0 && (words[1] != uint.MaxValue || words[2] != uint.MaxValue || words[3] != uint.MaxValue)
            || words[0] != 0 && (words[1] != expectedStream || words[2] >= vertexCount))
            throw new RenderContractException("RENDER_GEOMETRY_VALIDATION_RESULT");
        return new(words[0] != 0, words[1], words[2], (RenderGeometryFailureReason)(~words[3] & KnownReasonMask));
    }
}

/// <summary>Completed GPU guard provenance. Sources and output nodes identify the producer, not a proven
/// failing intermediate node. Sticky sampling invalidity may originate upstream of this producer.</summary>
public sealed record RenderGeometryFailureDiagnostic(string MeshId, string ResourceId, string ProducerPassId,
    string ProducerShaderSha256, long CompletedSubmission, uint FirstInvalidVertex,
    RenderGeometryFailureReason StreamReasons, bool HasReasonDetails,
    IReadOnlyList<int> ProducerOutputNodeIds, IReadOnlyList<ShaderSourceSpan> ProducerSources)
{
    public string ReasonScope => "union-of-invalid-vertices-in-stream";
    public string IntermediateCause => "unresolved; producer sources are navigation context, not a failing-node claim";
    public RenderingAuthoringDiagnostic ToAuthoringDiagnostic(long? revision = null, string? target = null)
        => RenderingAuthoringDiagnostics.Create("RENDER_GEOMETRY_GPU_INVALID",
            "Completed GPU geometry guard rejected mesh=" + MeshId + " vertex=" + FirstInvalidVertex,
            subject: "pass:" + ProducerPassId, actual: HasReasonDetails ? StreamReasons.ToString() : "legacy-guard-unspecified",
            hint: ReasonScope + "; " + IntermediateCause, revision: revision, target: target,
            connectionPath: ["pass:" + ProducerPassId, "resource:" + ResourceId, "mesh:" + MeshId, "vertex:" + FirstInvalidVertex]);
}

public sealed unsafe partial class ForwardRenderer
{
    private RenderGeometryFailureDiagnostic? _lastGeometryFailure;

    /// <summary>Readable on the owner thread after a failed frame, including a poisoned renderer.
    /// Does not map an image, field, or geometry buffer.</summary>
    public RenderGeometryFailureDiagnostic? InspectGeometryFailure()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_ownerThread != Environment.CurrentManagedThreadId) throw new RenderContractException("RENDER_THREAD");
        return _lastGeometryFailure;
    }

    private RenderContractException GeometryFailure(GeometryStream stream, RenderGeometryGuardReceipt receipt)
    {
        var producer = _pipelinePaths!.ColorPipeline!.Passes.Single(p => p.Writes(stream.Input.ResourceId));
        var program = producer.Shader?.Program;
        int[] roots = program is null ? [] : program.ComputePairOutputs is { } pair
            ? [pair.First.NodeId, pair.Second.NodeId] : [program.OutputNodeId];
        var sources = program is null ? [] : program.NativeFunctions.Select(f => f.Source)
            .Concat(program.Nodes.Where(n => roots.Contains(n.Id)).Select(n => (ShaderSourceSpan?)n.Source))
            .Where(s => s is not null).Select(s => s!).Distinct().Take(64).ToArray();
        _lastGeometryFailure = new(stream.Input.MeshId, stream.Input.ResourceId, producer.Id,
            producer.Shader?.Manifest.BinarySha256 ?? "", _completed, receipt.FirstInvalidVertex,
            receipt.Reasons, receipt.HasReasonDetails, Array.AsReadOnly(roots), Array.AsReadOnly(sources));
        var failure = new RenderContractException("RENDER_GEOMETRY_GPU_INVALID: mesh=" + stream.Input.MeshId
            + " vertex=" + receipt.FirstInvalidVertex + " pass=" + producer.Id + " resource=" + stream.Input.ResourceId
            + " reasons=" + (receipt.HasReasonDetails ? receipt.Reasons.ToString() : "legacy-guard-unspecified"));
        failure.Data[nameof(RenderGeometryFailureDiagnostic)] = _lastGeometryFailure;
        return failure;
    }
}
