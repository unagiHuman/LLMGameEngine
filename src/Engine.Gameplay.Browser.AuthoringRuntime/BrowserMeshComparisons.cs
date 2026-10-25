using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Gameplay.Browser;

/// <summary>Bounded private initial bytes. Every proposal compares current content, including signed zero.
/// The SHA fallback preserves all meshes when the private payload budget has been exhausted.</summary>
internal sealed class BrowserMeshComparisons
{
    internal const int MaximumSnapshotBytes=32*1024*1024;
    private sealed record Initial(int Count,string IndexSha256,string? VertexSha256,uint[]? Indices,ForwardVertex[]? Vertices);
    private readonly Dictionary<string,Initial> initial=new(StringComparer.Ordinal);
    private readonly int maximumBytes;
    internal long SnapshotBytes{get;private set;}
    internal BrowserMeshComparisons(int maximumBytes=MaximumSnapshotBytes)
    {
        if(maximumBytes is <0 or >MaximumSnapshotBytes)throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        this.maximumBytes=maximumBytes;
    }
    internal void AddOwned(ForwardMesh mesh)
    {
        // The caller passes the constructor's fresh ToForwardFrameInput copy. These arrays
        // have no author/module alias and never leave this private comparison owner.
        var indexBytes=MemoryMarshal.AsBytes(mesh.Indices.AsSpan());
        var vertexBytes=MemoryMarshal.AsBytes(mesh.Vertices.AsSpan());
        string indexSha=Hash(indexBytes);long size=(long)indexBytes.Length+vertexBytes.Length;
        bool snapshot=size<=maximumBytes-SnapshotBytes;
        initial.Add(mesh.Id,new(mesh.Vertices.Length,indexSha,snapshot?null:Hash(vertexBytes),snapshot?mesh.Indices:null,snapshot?mesh.Vertices:null));
        if(snapshot)SnapshotBytes+=size;
    }
    internal (string IndexSha256,bool VerticesChanged) Compare(ForwardMesh mesh)
    {
        if(!initial.TryGetValue(mesh.Id,out var original)||original.Count!=mesh.Vertices.Length)
            throw new GameException("BROWSER_SOURCE_FIXED_TOPOLOGY");
        var indexBytes=MemoryMarshal.AsBytes(mesh.Indices.AsSpan());
        bool indicesEqual=original.Indices is {} indices?indexBytes.SequenceEqual(MemoryMarshal.AsBytes(indices.AsSpan())):Hash(indexBytes)==original.IndexSha256;
        if(!indicesEqual)throw new GameException("BROWSER_SOURCE_FIXED_TOPOLOGY");
        var vertexBytes=MemoryMarshal.AsBytes(mesh.Vertices.AsSpan());
        bool verticesEqual=original.Vertices is {} vertices?vertexBytes.SequenceEqual(MemoryMarshal.AsBytes(vertices.AsSpan())):Hash(vertexBytes)==original.VertexSha256;
        return(original.IndexSha256,!verticesEqual);
    }
    internal void Clear(){initial.Clear();SnapshotBytes=0;}
    private static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
}
