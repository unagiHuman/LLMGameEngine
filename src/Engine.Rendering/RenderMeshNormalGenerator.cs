using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

/// <summary>Owned indexed normal generation for changing vertex positions on reusable topology.
/// Private validated indices and scatter scratch retain the original triangle/corner order.
/// Callers exclusively own their spans; ordinary mesh validation remains required.</summary>
public sealed class RenderMeshNormalGenerator : IDisposable
{
    public const int MaximumRetainedBytes = 196608 * 4 + 65536 * 12;
    private readonly object gate = new();
    private Topology? topology;
    private bool disposed;
    private bool inUse;
    private long builds, reuses;

    private sealed class Topology
    {
        internal readonly int VertexCount;
        internal readonly uint[] Indices;
        internal readonly Vector3[] Normals;
        internal int Bytes => Indices.Length * 4 + Normals.Length * 12;

        internal Topology(int vertexCount, ReadOnlySpan<uint> source)
        {
            VertexCount = vertexCount;
            Indices = source.ToArray();
            foreach (uint index in Indices)
                if (index >= vertexCount) throw new RenderContractException("MESH_INDEX");
            Normals = new Vector3[vertexCount];
        }

        internal bool Matches(int vertices, ReadOnlySpan<uint> indices) => VertexCount == vertices
            && indices.SequenceEqual(Indices);

        internal void Generate(Span<ForwardVertex> vertices)
        {
            using (RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.MeshTriangleNormals))
                RenderMeshNormalBackend.Accumulate(vertices, Indices, Normals);
            using (RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.MeshNormalNormalization))
                RenderMeshNormalBackend.Normalize(vertices, Normals);
        }
    }

    public void Generate(Span<ForwardVertex> vertices, ReadOnlySpan<uint> indices)
    {
        if (vertices.Length is < 3 or > 65536 || indices.Length is < 3 or > 196608 || indices.Length % 3 != 0)
            throw new RenderContractException("MESH_SHAPE");
        ReadOnlySpan<byte> vertexBytes = MemoryMarshal.AsBytes(vertices);
        if (vertexBytes.Overlaps(MemoryMarshal.AsBytes(indices))) throw new RenderContractException("MESH_NORMAL_ALIAS");
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (inUse) throw new RenderContractException("MESH_NORMAL_REENTRANT");
            inUse = true;
            try
            {
                var next = topology;
                bool reuse = next is not null && next.Matches(vertices.Length, indices);
                if (!reuse) next = new Topology(vertices.Length, indices);
                next!.Generate(vertices);
                // A diagnostic callback may Dispose on this thread. Never resurrect its owner.
                if (!disposed) topology = next;
                if (reuse) reuses++; else builds++;
            }
            finally { inUse = false; }
        }
    }

    /// <summary>Logical owned array payload, excluding object headers and GC-uncollected candidates.</summary>
    public RenderMeshNormalObservation Inspect()
    {
        lock (gate) return new(builds, reuses, topology?.Bytes ?? 0, disposed);
    }

    public void Dispose()
    {
        lock (gate) { topology = null; disposed = true; }
    }
}

public readonly record struct RenderMeshNormalObservation(long Builds, long Reuses, int RetainedBytes, bool Disposed);
