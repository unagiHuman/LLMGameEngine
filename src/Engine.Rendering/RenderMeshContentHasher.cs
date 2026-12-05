using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace Engine.Rendering;

/// <summary>Exact SHA256 of vertex bytes followed by index bytes. The cache owns one bounded
/// snapshot and one reusable scratch buffer; neither array identity nor mesh ID is a content proof.</summary>
public sealed class RenderMeshContentHasher : IDisposable
{
    public const int MaximumBytes = 65536 * 32 + 196608 * 4;
    public const int MaximumRetainedBytes = MaximumBytes * 2;
    private readonly object gate = new();
    private byte[]? bytes;
    private byte[]? scratch;
    private int vertexBytes;
    private string? digest;
    private bool disposed;
    private long requests, reuses, hashes;
    private readonly RenderBudgetPolicy? deviceBudget;
    public RenderMeshContentHasher(){}
    public RenderMeshContentHasher(RenderBudgetPolicy deviceBudget)=>this.deviceBudget=deviceBudget??throw new ArgumentNullException(nameof(deviceBudget));

    public string Compute(ReadOnlySpan<ForwardVertex> vertices, ReadOnlySpan<uint> indices)
    {
        using var phase = RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.MeshContentHash);
        // The current Mesh layout and supported CPU targets use these exact little-endian bytes.
        // Do not change float bits, normals, signed zero, index order or the SHA256 algorithm.
        if (!BitConverter.IsLittleEndian || Unsafe.SizeOf<ForwardVertex>() != 32)
            throw new RenderContractException("MESH_CONTENT_LAYOUT");
        RenderSceneBudget.ValidateMeshShape(vertices.Length, indices.Length, deviceBudget is not null, source: "Mesh content hash");
        long length=checked((long)vertices.Length*32+(long)indices.Length*4);
        deviceBudget?.ValidateInput(length);
        if (length > Array.MaxLength)
            throw new RenderContractException("MESH_SHAPE",
                $"Mesh content hash: vertices={vertices.Length}, indices={indices.Length}, packed bytes={length}, maximum bytes={Array.MaxLength}. Split the mesh before hashing.");
        var v = MemoryMarshal.AsBytes(vertices);
        var i = MemoryMarshal.AsBytes(indices);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            requests++;
            if (bytes is { } previous && vertexBytes == v.Length && previous.Length == v.Length + i.Length
                && v.SequenceEqual(previous.AsSpan(0, v.Length)) && i.SequenceEqual(previous.AsSpan(v.Length)))
            {
                reuses++;
                return digest!;
            }
            // Hash the owned snapshot. A failure before publication keeps the previous entry.
            var next = scratch;
            scratch = null;
            if (next is null || next.Length != v.Length + i.Length) next = new byte[v.Length + i.Length];
            v.CopyTo(next); i.CopyTo(next.AsSpan(v.Length));
            string nextDigest;
            try { nextDigest = RenderMeshHashBackend.Compute(next); }
            catch { scratch = next; throw; }
            scratch = bytes;
            bytes = next; vertexBytes = v.Length; digest = nextDigest; hashes++;
            return nextDigest;
        }
    }

    /// <summary>Hash a validated mesh including optional vertex streams. Meshes without streams keep the base content digest.</summary>
    public string Compute(ForwardMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Validate(deviceBudget);
        if (mesh.TangentData.IsEmpty && !mesh.HasVertexStreams) return Compute(mesh.Vertices, mesh.Indices);
        return ComputeMeshContent(mesh);
    }

    internal static string ComputeMeshContent(ForwardMesh mesh)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()));
        hash.AppendData(MemoryMarshal.AsBytes(mesh.Indices.AsSpan()));
        if (!mesh.TangentData.IsEmpty)
        {
            hash.AppendData("tangents-v1"u8);
            hash.AppendData(MemoryMarshal.AsBytes(mesh.TangentData));
        }
        mesh.AppendVertexStreamsToHash(hash);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    internal static string ComputeOwned(ReadOnlySpan<byte> vertices, ReadOnlySpan<byte> indices)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(vertices); sha.AppendData(indices);
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    /// <summary>Tool-only logical retained bytes and operations; not a physical heap measurement.</summary>
    public RenderMeshHashObservation Inspect()
    {
        lock (gate) return new(requests, reuses, hashes, bytes?.Length ?? 0, disposed)
            { ScratchBytes = scratch?.Length ?? 0 };
    }

    public void Dispose()
    {
        lock (gate) { bytes = null; scratch = null; digest = null; vertexBytes = 0; disposed = true; }
    }
}

public readonly record struct RenderMeshHashObservation(long Requests, long Reuses, long Hashes,
    int CachedBytes, bool Disposed)
{
    public int ScratchBytes { get; init; }
    public int RetainedBytes => checked(CachedBytes + ScratchBytes);
}
