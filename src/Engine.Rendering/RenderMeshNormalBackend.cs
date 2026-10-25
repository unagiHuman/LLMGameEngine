using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

// Only the owning generator supplies these private validated indices and exclusive scratch.
// Browser calls pin all managed arrays synchronously: C allocates and retains no memory.
internal static partial class RenderMeshNormalBackend
{
    internal static unsafe void Accumulate(Span<ForwardVertex> vertices, ReadOnlySpan<uint> indices,
        Span<Vector3> normals)
    {
        if (OperatingSystem.IsBrowser())
        {
            if (!BitConverter.IsLittleEndian || Unsafe.SizeOf<ForwardVertex>() != 32 || Unsafe.SizeOf<Vector3>() != 12)
                throw new RenderContractException("MESH_NORMAL_NATIVE_LAYOUT");
            fixed (ForwardVertex* vertex = vertices)
            fixed (uint* index = indices)
            fixed (Vector3* scratch = normals)
                if (AccumulateNative(vertex, index, scratch, vertices.Length, indices.Length) != 1)
                    throw new RenderContractException("MESH_NORMAL_NATIVE");
            return;
        }
        normals.Clear();
        ref var first = ref MemoryMarshal.GetReference(vertices);
        ref var normal = ref MemoryMarshal.GetReference(normals);
        for (int i = 0; i < indices.Length; i += 3)
        {
            int a = (int)indices[i], b = (int)indices[i + 1], c = (int)indices[i + 2];
            var n = Vector3.Cross(Unsafe.Add(ref first, b).Position - Unsafe.Add(ref first, a).Position,
                Unsafe.Add(ref first, c).Position - Unsafe.Add(ref first, a).Position);
            Unsafe.Add(ref normal, a) += n; Unsafe.Add(ref normal, b) += n; Unsafe.Add(ref normal, c) += n;
        }
    }

    internal static unsafe void Normalize(Span<ForwardVertex> vertices, ReadOnlySpan<Vector3> normals)
    {
        if (OperatingSystem.IsBrowser())
        {
            fixed (ForwardVertex* vertex = vertices)
            fixed (Vector3* scratch = normals)
                if (NormalizeNative(vertex, scratch, vertices.Length) != 1)
                    throw new RenderContractException("MESH_NORMAL_NATIVE");
            return;
        }
        ref var first = ref MemoryMarshal.GetReference(vertices);
        ref var normal = ref MemoryMarshal.GetReference(normals);
        for (int i = 0; i < vertices.Length; i++)
        {
            var n = Unsafe.Add(ref normal, i);
            Unsafe.Add(ref first, i).Normal = n.LengthSquared() > 1e-20f ? Vector3.Normalize(n) : Vector3.UnitY;
        }
    }

    [LibraryImport("__Internal", EntryPoint = "engine_mesh_triangle_normals")]
    private static unsafe partial int AccumulateNative(ForwardVertex* vertices, uint* indices,
        Vector3* normals, int vertexCount, int indexCount);

    [LibraryImport("__Internal", EntryPoint = "engine_mesh_normalize")]
    private static unsafe partial int NormalizeNative(ForwardVertex* vertices, Vector3* normals, int vertexCount);
}
