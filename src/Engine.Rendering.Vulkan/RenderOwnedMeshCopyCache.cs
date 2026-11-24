using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>CPU storage observations, independent of asset validation and GPU success.
/// Hits/Misses count preparation attempts; CopiedPayloadBytes counts completed owned copies,
/// including candidates later discarded. Count is the current committed mesh set.</summary>
public sealed record RenderOwnedMeshCopyObservation(int OwnerThreadId, long Hits, long Misses,
    long Commits, int Count, long CopiedPayloadBytes);

// One renderer owns this cache on its permanent render thread. Inputs must be the private
// immutable mesh references of RenderSceneFrame, never a public mutable ForwardFrameInput.
// Copies are read-only by internal ownership. Only the successful frame's Fence may commit;
// preparation or copying alone neither accepts a GPU candidate nor publishes its resources.
internal sealed class RenderOwnedMeshCopyCache
{
    internal const int MaximumMeshes = 128;
    private readonly int ownerThreadId = Environment.CurrentManagedThreadId;
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly string[] removedIds = new string[MaximumMeshes];
    private long generation, nextSequence, committedSequence;
    private long hits, misses, commits, copiedPayloadBytes;

    private sealed record Entry(ForwardMesh Source, ForwardMesh Copy);

    internal sealed class Batch
    {
        internal RenderOwnedMeshCopyCache Owner { get; }
        internal long Generation { get; }
        internal long Sequence { get; }
        internal ForwardMesh[] Sources { get; }
        internal HashSet<string> SourceIds { get; }
        internal bool Resolved { get; set; }
        // The array belongs to a private RenderInput. Neither callers nor the renderer may
        // mutate the contained storage, including cache hits shared with earlier frames.
        internal ForwardMesh[] Copies { get; }

        internal Batch(RenderOwnedMeshCopyCache owner, long generation, long sequence,
            ForwardMesh[] sources, HashSet<string> ids, ForwardMesh[] copies)
        { Owner = owner; Generation = generation; Sequence = sequence; Sources = sources; SourceIds = ids; Copies = copies; }
    }

    internal Batch Prepare(ForwardMesh[] immutable, Func<ForwardMesh[], ForwardMesh[]> copier)
    {
        Own(); ArgumentNullException.ThrowIfNull(immutable); ArgumentNullException.ThrowIfNull(copier);
        if (immutable.Length > MaximumMeshes) throw new RenderContractException("OWNED_MESH_COPY_CAPACITY");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mesh in immutable)
            if (mesh is null || string.IsNullOrEmpty(mesh.Id) || mesh.Vertices is null || mesh.Indices is null || !ids.Add(mesh.Id))
                throw new RenderContractException("OWNED_MESH_COPY_INPUT");

        var sources = immutable.ToArray();
        var output = new ForwardMesh[sources.Length];
        var missing = new List<ForwardMesh>();
        for (int i = 0; i < sources.Length; i++)
        {
            var source = sources[i];
            if (entries.TryGetValue(source.Id, out var entry) && SameSource(entry.Source, source))
            { output[i] = entry.Copy; hits++; }
            else { missing.Add(source); misses++; }
        }
        if (missing.Count > 0)
        {
            var missingSources = missing.ToArray();
            var copied = copier(missingSources);
            if (copied is null || copied.Length != missingSources.Length || ReferenceEquals(copied, missingSources))
                throw new RenderContractException("OWNED_MESH_COPY_PROOF");
            long payload = 0;
            for (int i = 0; i < copied.Length; i++)
            {
                var source = missingSources[i]; var copy = copied[i];
                if (copy is null || ReferenceEquals(source, copy) || copy.Id != source.Id
                    || copy.AssetSha256 != source.AssetSha256 || copy.SourceSymbol != source.SourceSymbol
                    || copy.Vertices is null || copy.Indices is null
                    || source.Vertices.Length != copy.Vertices.Length || source.Indices.Length != copy.Indices.Length
                    || missingSources.Any(candidate => ReferenceEquals(candidate.Vertices, copy.Vertices)
                        || ReferenceEquals(candidate.Indices, copy.Indices)))
                    throw new RenderContractException("OWNED_MESH_COPY_PROOF");
                // Exact contents are supplied by the trusted renderer's copier (the existing
                // joined CPU service or direct deep-copy helper). Re-scanning large bytes here
                // would duplicate that work; usual private-token/asset validation still applies.
                payload += (long)MemoryMarshal.AsBytes(copy.Vertices.AsSpan()).Length + (long)copy.Indices.Length * sizeof(uint);
            }
            int missed = 0;
            for (int i = 0; i < output.Length; i++)
                if (output[i] is null) output[i] = copied[missed++];
            copiedPayloadBytes += payload;
        }
        return new(this, generation, ++nextSequence, sources, ids, output);
    }

    // This overload exercises exactly the immutable frame's private bridge without exporting
    // its mutable arrays. Production frame recording can use the array overload and retain
    // its RenderInput token alongside the Batch until the successful Fence completes.
    internal Batch Prepare(RenderSceneFrame frame, Func<ForwardMesh[], ForwardMesh[]> copier)
    {
        Own(); ArgumentNullException.ThrowIfNull(frame);
        Batch? batch = null;
        var input = frame.CopyForRendering(meshes =>
        { batch = Prepare(meshes, copier); return batch.Copies; });
        input.Require(input.Input);
        return batch ?? throw new RenderContractException("OWNED_MESH_COPY_INPUT");
    }

    internal void Commit(Batch batch)
    {
        Own(); Require(batch);
        if (batch.Sequence <= committedSequence) throw new RenderContractException("OWNED_MESH_COPY_COMMIT_ORDER");
        int removed = 0;
        foreach (var id in entries.Keys)
            if (!batch.SourceIds.Contains(id)) removedIds[removed++] = id;
        for (int i = 0; i < removed; i++) { entries.Remove(removedIds[i]); removedIds[i] = null!; }
        for (int i = 0; i < batch.Sources.Length; i++)
        {
            var source = batch.Sources[i]; var copy = batch.Copies[i];
            // Two pending frames can independently copy the same new source. Once its first
            // successful copy is accepted, later success keeps that stable cached storage.
            if (!entries.TryGetValue(source.Id, out var entry) || !ReferenceEquals(entry.Source, source))
                entries[source.Id] = new(source, copy);
        }
        batch.Resolved = true; committedSequence = batch.Sequence; commits++;
    }

    internal void Discard(Batch batch) { Own(); Require(batch); batch.Resolved = true; }

    internal void Clear()
    { Own(); entries.Clear(); generation++; }

    internal RenderOwnedMeshCopyObservation Inspect()
    { Own(); return new(ownerThreadId, hits, misses, commits, entries.Count, copiedPayloadBytes); }

    // Both objects are private immutable frame inputs. A matching declared hash alone is
    // never a proof: compare every metadata field and the actual payload bytes. Cache
    // publication remains tied to the successfully completed renderer generation.
    private static bool SameSource(ForwardMesh a, ForwardMesh b)
        => ReferenceEquals(a,b) || (a.Id==b.Id && a.AssetSha256==b.AssetSha256
            && a.SourceSymbol==b.SourceSymbol && a.FixedTopologyMotion==b.FixedTopologyMotion
            && MemoryMarshal.AsBytes(a.Vertices.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.Vertices.AsSpan()))
            && a.Indices.AsSpan().SequenceEqual(b.Indices) && a.SameVertexStreams(b));

    private void Require(Batch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (!ReferenceEquals(batch.Owner, this) || batch.Generation != generation || batch.Resolved)
            throw new RenderContractException("OWNED_MESH_COPY_BATCH");
    }

    private void Own()
    {
        if (Environment.CurrentManagedThreadId != ownerThreadId)
            throw new RenderContractException("OWNED_MESH_COPY_OWNER_THREAD");
    }
}
