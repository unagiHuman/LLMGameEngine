using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

/// <summary>Immutable bind-pose influences and the joint palette for one rendered pose.</summary>
public sealed class RenderGpuSkinning
{
    private readonly uint[] influences;
    private readonly Matrix4x4[] inverseBind;
    private readonly Matrix4x4[] palette;

    public RenderGpuSkinning(ReadOnlySpan<SkinVertex> vertices, ReadOnlySpan<Matrix4x4> inverseBind,
        ReadOnlySpan<Matrix4x4> pose, RenderBudgetPolicy? budget = null)
    {
        int jointLimit = budget is null ? CpuSkinning.DefaultMaximumJoints : (int)Math.Min(Array.MaxLength, budget.InputBytes / 128);
        int influenceLimit = budget is null ? 4 : CpuSkinning.MaximumInfluences;
        if (vertices.IsEmpty || inverseBind.Length < 1 || inverseBind.Length > jointLimit || inverseBind.Length != pose.Length)
            throw new RenderContractException("SKIN_SHAPE", $"GPU skinning requires at least one vertex and 1..{jointLimit} joints.");
        (budget ?? RenderBudgetPolicy.Compatibility).ValidateInput(checked(vertices.Length * 64L + pose.Length * 128L));
        this.inverseBind = inverseBind.ToArray();
        palette = CreatePalette(this.inverseBind, pose);
        influences = new uint[checked(vertices.Length * 16)];
        for (int vertex = 0; vertex < vertices.Length; vertex++)
        {
            var source = vertices[vertex];
            if (source?.Joints is null || source.Weights is null || source.Joints.Length != source.Weights.Length ||
                (source.Joints.Length != 4 && source.Joints.Length != influenceLimit))
                throw new RenderContractException("SKIN_INFLUENCE_COUNT", $"GPU skinning requires 4..{influenceLimit} influence lanes.");
            float sum = 0;
            for (int lane = 0; lane < source.Joints.Length; lane++)
            {
                int joint = source.Joints[lane];
                float weight = source.Weights[lane];
                if (joint < 0 || joint >= pose.Length) throw new RenderContractException("SKIN_INVALID_INDEX");
                if (!float.IsFinite(weight) || weight < 0 || weight > 1) throw new RenderContractException("SKIN_INVALID_WEIGHT");
                sum += weight;
                influences[vertex * 16 + lane] = (uint)joint;
                influences[vertex * 16 + 8 + lane] = BitConverter.SingleToUInt32Bits(weight);
            }
            if (MathF.Abs(sum - 1) > 1e-5f) throw new RenderContractException("SKIN_INVALID_WEIGHT");
        }
    }

    private RenderGpuSkinning(RenderGpuSkinning source, Matrix4x4[] palette)
    {
        influences = source.influences;
        inverseBind = source.inverseBind;
        this.palette = palette;
    }

    /// <summary>Replace the palette while retaining the immutable influence stream and its correspondence.</summary>
    public RenderGpuSkinning WithPose(ReadOnlySpan<Matrix4x4> pose) => new(this, CreatePalette(inverseBind, pose));

    private static Matrix4x4[] CreatePalette(ReadOnlySpan<Matrix4x4> inverseBind, ReadOnlySpan<Matrix4x4> pose)
    {
        if (inverseBind.Length != pose.Length) throw new RenderContractException("SKIN_SHAPE");
        var result = new Matrix4x4[pose.Length];
        for (int i = 0; i < pose.Length; i++)
        {
            var transform = inverseBind[i] * pose[i];
            if (!RenderMath.Finite(transform) || transform.M14 != 0 || transform.M24 != 0 || transform.M34 != 0 || transform.M44 != 1)
                throw new RenderContractException("SKIN_POSE");
            result[i] = transform;
        }
        return result;
    }

    internal int VertexCount => influences.Length / 16;
    internal int JointCount => palette.Length;
    internal long LogicalBytes => influences.LongLength * sizeof(uint) + palette.LongLength * 128;
    internal ReadOnlySpan<byte> InfluenceBytes => MemoryMarshal.AsBytes(influences.AsSpan());
    internal ReadOnlySpan<byte> PaletteBytes => MemoryMarshal.AsBytes(palette.AsSpan());
    internal bool SameBinding(RenderGpuSkinning other) => ReferenceEquals(influences, other.influences);
}
