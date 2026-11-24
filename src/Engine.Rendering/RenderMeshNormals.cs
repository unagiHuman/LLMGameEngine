using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

/// <summary>Area-weighted indexed triangle normals, in the declared triangle and corner order.
/// Only Normal is written. The caller exclusively owns the spans during this operation;
/// the usual mesh/frame validation is still required before publication.</summary>
public static class RenderMeshNormals
{
    /// <summary>Recompute normals on an owned copy without changing the vertex order or any additional streams.</summary>
    public static ForwardMesh Generate(ForwardMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        var vertices = mesh.Vertices.ToArray();
        var indices = mesh.Indices.ToArray();
        Generate(vertices.AsSpan(), indices);
        var result = mesh with { Vertices = vertices, Indices = indices };
        using var hasher = new RenderMeshContentHasher();
        return result with { AssetSha256 = hasher.Compute(result) };
    }

    public static void Generate(Span<ForwardVertex> vertices, ReadOnlySpan<uint> indices)
    {
        RenderSceneBudget.ValidateMeshShape(vertices.Length, indices.Length, hasDeviceBudget: false, source: "Mesh normals");
        ReadOnlySpan<byte> vertexBytes = MemoryMarshal.AsBytes(vertices);
        if (vertexBytes.Overlaps(MemoryMarshal.AsBytes(indices)))
            throw new RenderContractException("MESH_NORMAL_ALIAS");
        // Reject malformed topology before any write. The hot loop checks its three loaded
        // indices as well: even a caller violating exclusive ownership cannot cause an
        // unchecked reference outside the vertex/normal arrays.
        foreach (uint index in indices)
            if (index >= vertices.Length) throw new RenderContractException("MESH_INDEX");
        var normals = ArrayPool<Vector3>.Shared.Rent(vertices.Length);
        try
        {
            ref var vertex = ref MemoryMarshal.GetReference(vertices);
            ref var normal = ref MemoryMarshal.GetArrayDataReference(normals);
            using (RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.MeshTriangleNormals))
            {
                normals.AsSpan(0, vertices.Length).Clear();
                for (int i = 0; i < indices.Length; i += 3)
                {
                    uint ia = indices[i], ib = indices[i + 1], ic = indices[i + 2];
                    if (ia >= vertices.Length || ib >= vertices.Length || ic >= vertices.Length)
                        throw new RenderContractException("MESH_INDEX");
                    int a = (int)ia, b = (int)ib, c = (int)ic;
                    var n = Vector3.Cross(Unsafe.Add(ref vertex, b).Position - Unsafe.Add(ref vertex, a).Position,
                        Unsafe.Add(ref vertex, c).Position - Unsafe.Add(ref vertex, a).Position);
                    // Keep the exact order, including a repeated corner's multiple additions.
                    Unsafe.Add(ref normal, a) += n; Unsafe.Add(ref normal, b) += n; Unsafe.Add(ref normal, c) += n;
                }
            }
            using (RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.MeshNormalNormalization))
                for (int i = 0; i < vertices.Length; i++)
                {
                    var n = Unsafe.Add(ref normal, i);
                    Unsafe.Add(ref vertex, i).Normal = n.LengthSquared() > 1e-20f ? Vector3.Normalize(n) : Vector3.UnitY;
                }
        }
        finally { ArrayPool<Vector3>.Shared.Return(normals); }
    }
}
