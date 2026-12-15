using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

/// <summary>Immutable target-major relative vertex deltas and weights for a Vulkan compute pose.</summary>
public sealed class RenderGpuMorph
{
    public const int DefaultMaximumTargets = 8;
    public const int BudgetedMaximumTargets = 64;
    private readonly Vector4[] deltas;
    private readonly float[] weights;

    /// <param name="vertexCount">Number of vertices in the bound mesh.</param>
    /// <param name="deltas">Three vectors per vertex per target, in position, normal, tangent order. Unused channels are zero.</param>
    /// <param name="weights">One finite scalar per target. Extrapolation is allowed.</param>
    /// <param name="budget">Explicit policy for more than eight targets and larger input payloads.</param>
    public RenderGpuMorph(int vertexCount, ReadOnlySpan<Vector4> deltas, ReadOnlySpan<float> weights,
        RenderBudgetPolicy? budget = null)
    {
        int limit = budget is null ? DefaultMaximumTargets : (int)Math.Min(Array.MaxLength, budget.InputBytes / (48L * Math.Max(1, vertexCount)));
        if (vertexCount < 1 || weights.Length < 1 || weights.Length > limit ||
            deltas.Length != vertexCount * 3L * weights.Length)
            throw new RenderContractException("GPU_MORPH_SHAPE", $"Supply three deltas per vertex for each of 1..{limit} targets.");
        (budget ?? RenderBudgetPolicy.Compatibility).ValidateInput(deltas.Length * 16L + PaddedWeightCount(weights.Length) * 4L);
        foreach (var delta in deltas)
            if (!RenderMath.Finite(delta) || delta.W != 0) throw new RenderContractException("GPU_MORPH_DELTA");
        for (int i = 2; i < deltas.Length; i += 3)
            if (deltas[i] != Vector4.Zero) { HasTangentDeltas = true; break; }
        VertexCount = vertexCount;
        TargetCount = weights.Length;
        this.deltas = deltas.ToArray();
        this.weights = PackWeights(weights);
    }

    private RenderGpuMorph(RenderGpuMorph source, ReadOnlySpan<float> weights)
    {
        VertexCount = source.VertexCount;
        HasTangentDeltas = source.HasTangentDeltas;
        TargetCount = source.TargetCount;
        deltas = source.deltas;
        if (weights.Length != TargetCount) throw new RenderContractException("GPU_MORPH_WEIGHT_COUNT");
        this.weights = PackWeights(weights);
    }

    public int VertexCount { get; }
    public int TargetCount { get; }
    internal bool HasTangentDeltas { get; }
    public IReadOnlyList<Vector4> Deltas => Array.AsReadOnly(deltas);
    public RenderGpuMorph WithWeights(ReadOnlySpan<float> values) =>
        values.SequenceEqual(weights.AsSpan(0, TargetCount)) ? this : new(this, values);

    private static int PaddedWeightCount(int count) => (count + 3) & ~3;

    private static float[] PackWeights(ReadOnlySpan<float> values)
    {
        foreach (float value in values)
            if (!float.IsFinite(value)) throw new RenderContractException("GPU_MORPH_WEIGHT_NONFINITE");
        var packed = new float[PaddedWeightCount(values.Length)];
        values.CopyTo(packed);
        return packed;
    }

    internal long LogicalBytes => deltas.LongLength * 16 + weights.LongLength * sizeof(float);
    internal ReadOnlySpan<byte> DeltaBytes => MemoryMarshal.AsBytes(deltas.AsSpan());
    internal ReadOnlySpan<byte> WeightBytes => MemoryMarshal.AsBytes(weights.AsSpan());
    internal bool SameBinding(RenderGpuMorph other) => ReferenceEquals(deltas, other.deltas);
}

