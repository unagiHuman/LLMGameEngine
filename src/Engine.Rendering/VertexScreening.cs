using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

/// <summary>Looks through whole arrays at once for the per-frame checks of moving meshes. A pass here implies that the
/// value-by-value check passes: it uses the same derived values and limits. After a failure the caller runs that check,
/// which decides and names the cause. Zero times a finite value is zero; times an infinity or NaN it is NaN.</summary>
internal static class VertexScreening
{
    private const int VertexVectors = 2;

    /// <summary>On a pass also returns how far these vertices reach, for <see cref="ConservativeMeshProof"/>. It holds for the
    /// arrays as they are now, so a caller may only use it within the same validation.</summary>
    internal static ConservativeMeshProof.Bounds? Mesh(ReadOnlySpan<ForwardVertex> vertices, float minimumNormalSquared)
    {
        if (vertices.IsEmpty || Unsafe.SizeOf<ForwardVertex>() != VertexVectors * 16) return null;
        var pairs = MemoryMarshal.Cast<ForwardVertex, Vector4>(vertices);
        Vector4 sum = Vector4.Zero, reach = Vector4.Zero;
        float least = float.PositiveInfinity, most = 0, lengths = 0;
        for (int i = 0; i < vertices.Length; i++)
        {
            var first = pairs[2 * i];
            sum += first * 0f + pairs[2 * i + 1] * 0f;
            reach = Vector4.Max(reach, Vector4.Abs(first));
            float length = vertices[i].Normal.LengthSquared();
            lengths += length * 0f;
            least = MathF.Min(least, length);
            most = MathF.Max(most, length);
        }
        if (sum != Vector4.Zero || lengths != 0 || !(least >= minimumNormalSquared)) return null;
        // Three float products and two sums are off by far less than one part in a million here.
        return new(reach.X, reach.Y, reach.Z, least * (1 - 1e-6), most * (1 + 1e-6));
    }

    internal static bool Colors(ReadOnlySpan<Vector4> colors)
    {
        Vector4 sum = Vector4.Zero, low = Vector4.Zero, high = Vector4.One;
        foreach (ref readonly var color in colors)
        {
            sum += color * 0f;
            low = Vector4.Min(low, color);
            high = Vector4.Max(high, color);
        }
        return sum == Vector4.Zero && low == Vector4.Zero && high == Vector4.One;
    }

    internal static bool Indices(ReadOnlySpan<uint> indices, int vertexCount)
    {
        var wide = MemoryMarshal.Cast<uint, Vector<uint>>(indices);
        var most = Vector<uint>.Zero;
        foreach (ref readonly var part in wide) most = Vector.Max(most, part);
        uint highest = 0;
        for (int i = 0; i < Vector<uint>.Count; i++) highest = Math.Max(highest, most[i]);
        foreach (uint index in indices[(wide.Length * Vector<uint>.Count)..]) highest = Math.Max(highest, index);
        return indices.IsEmpty || highest < (uint)vertexCount;
    }

    internal static bool Derived(ReadOnlySpan<ForwardVertex> vertices, Matrix4x4 worldMatrix, Matrix4x4 clip,
        Matrix4x4 lightClip, Matrix4x4 normal, Vector3 eye, bool orthographic, float minimumNormalSquared)
    {
        var sum = Vector4.Zero;
        float least = float.PositiveInfinity;
        foreach (ref readonly var vertex in vertices)
        {
            var position = new Vector4(vertex.Position, 1);
            var world = Vector4.Transform(position, worldMatrix);
            var n = Vector3.TransformNormal(vertex.Normal, normal);
            float length = n.LengthSquared();
            sum += (world * 0f + Vector4.Transform(position, clip) * 0f) +
                (Vector4.Transform(position, lightClip) * 0f + new Vector4(n, length) * 0f);
            if (!orthographic)
            {
                var direction = eye - new Vector3(world.X, world.Y, world.Z);
                sum += new Vector4(direction, direction.LengthSquared()) * 0f;
            }
            least = MathF.Min(least, length);
        }
        return sum == Vector4.Zero && least >= minimumNormalSquared;
    }
}
