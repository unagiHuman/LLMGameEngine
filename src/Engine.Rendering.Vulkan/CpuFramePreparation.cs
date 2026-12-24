using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Owner-local CPU work counters. These do not certify GPU timing or image quality.</summary>
public sealed record RenderCpuPreparationObservation(string Mode,long FrameIsolations,long FrameValidations,
    long MaterialValidations,long PreparedSourceReuses,long MeshHashes,long MeshByteReuses,long InstancePacks,
    long InstancePackReuses,long InstanceUploads,long InstanceUploadReuses,long UniformUploads,long UniformUploadReuses)
{
    public long InstanceUploadBytes { get; init; }
    public long AttributeUploads { get; init; }
    public long AttributeUploadBytes { get; init; }
    public Dictionary<string,string> MeshContentSha256{get;init;}=new(StringComparer.Ordinal);
    public long ValidatedFrameReuses {get;init;}
    /// <summary>Successful fixed-size vertex writes after the previous completed Fence, preserving both native mesh buffers.</summary>
    public long MeshVertexOnlyUpdates {get;init;}
    /// <summary>Bytes in those successful CPU vertex writes; not GPU execution or image-transfer bytes.</summary>
    public long MeshVertexOnlyUploadBytes {get;init;}
    /// <summary>Unchanged exact index payloads whose native upload was omitted during a vertex-only update.</summary>
    public long MeshIndexUploadReuses {get;init;}
    public long InstanceRowsPacked { get; init; }
    public long InstancePackingComparedBytes { get; init; }
    public long AdditionalViewInstanceRowsCopied { get; init; }
    public long AdditionalViewInstanceUploadReuses { get; init; }
    public long RetainedInstanceCandidateRows { get; init; }
}

public sealed unsafe partial class ForwardRenderer
{
    // Comparison only: choose once for this renderer, never by Tick or by authored Sample identity.
    private readonly bool _legacyCpuPreparation=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_CPU_PREPARATION")=="1";
    private long _cpuValidatedFrameReuses;
    private long _cpuMeshVertexOnlyUpdates,_cpuMeshVertexOnlyUploadBytes,_cpuMeshIndexUploadReuses;
    private long _cpuInstanceUploadBytes, _cpuAttributeUploads, _cpuAttributeUploadBytes;
    private long _cpuInstanceRowsPacked, _cpuInstancePackingComparedBytes;
    private long _cpuAdditionalViewInstanceRowsCopied, _cpuAdditionalViewInstanceUploadReuses;
    private long _cpuRetainedInstanceCandidateRows;
    private long _cpuFrameIsolations,_cpuFrameValidations,_cpuMaterialValidations,_cpuPreparedSourceReuses,
        _cpuMeshHashes,_cpuMeshByteReuses,_cpuInstancePacks,_cpuInstancePackReuses,_cpuInstanceUploads,
        _cpuInstanceUploadReuses,_cpuUniformUploads,_cpuUniformUploadReuses;
    public RenderCpuPreparationObservation InspectCpuPreparation()
    {
        Own();return new(_legacyCpuPreparation?"legacy-comparison":"isolated-frame-and-exact-bytes",
            _cpuFrameIsolations,_cpuFrameValidations,_cpuMaterialValidations,_cpuPreparedSourceReuses,
            _cpuMeshHashes,_cpuMeshByteReuses,_cpuInstancePacks,_cpuInstancePackReuses,_cpuInstanceUploads,
            _cpuInstanceUploadReuses,_cpuUniformUploads,_cpuUniformUploadReuses)
        {InstanceUploadBytes=_cpuInstanceUploadBytes,AttributeUploads=_cpuAttributeUploads,AttributeUploadBytes=_cpuAttributeUploadBytes,
            MeshContentSha256=_meshes.ToDictionary(p=>p.Key,p=>p.Value.Hash,StringComparer.Ordinal),ValidatedFrameReuses=_cpuValidatedFrameReuses,
            MeshVertexOnlyUpdates=_cpuMeshVertexOnlyUpdates,MeshVertexOnlyUploadBytes=_cpuMeshVertexOnlyUploadBytes,
            MeshIndexUploadReuses=_cpuMeshIndexUploadReuses, InstanceRowsPacked=_cpuInstanceRowsPacked,
            InstancePackingComparedBytes=_cpuInstancePackingComparedBytes,
            AdditionalViewInstanceRowsCopied=_cpuAdditionalViewInstanceRowsCopied,
            AdditionalViewInstanceUploadReuses=_cpuAdditionalViewInstanceUploadReuses,
            RetainedInstanceCandidateRows=_cpuRetainedInstanceCandidateRows};
    }
    // This proof is constructed only after the private snapshot passed all public frame/material checks and
    // native asset preparation. It is valid for this exact input in the current synchronous Draw only.
    private sealed record PreparedFrameAssets(ForwardFrameInput Input);
    private ForwardFrameInput IsolateCpuFrame(ForwardFrameInput input)
    {
        ForwardFrameInput result;
        try{result=CopyInput(input);}
        catch(RenderContractException error) when(error.Code=="RELOAD_INPUT_NULL")
        {
            // Preserve the public frame diagnostic on malformed inputs; no private proof is issued.
            ForwardFrameValidation.Validate(input);throw;
        }
        _cpuFrameIsolations++;return result;
    }
    private void RequirePreparedFrame(PreparedFrameAssets prepared,ForwardFrameInput input)
    {
        if(!ReferenceEquals(prepared.Input,input))throw new RenderContractException("CPU_PREPARATION_INPUT");
        _cpuPreparedSourceReuses++;
    }
    private readonly byte[] _uploadedFrameUniform;
    private bool _frameUniformUploaded;
    private void UploadFrameUniform(ReadOnlySpan<byte> bytes)
    {
        if(!_legacyCpuPreparation&&_frameUniformUploaded&&bytes.SequenceEqual(_uploadedFrameUniform))
        {_cpuUniformUploadReuses++;return;}
        Write(_uniform,bytes);_cpuUniformUploads++;
        if(!_legacyCpuPreparation){bytes.CopyTo(_uploadedFrameUniform);_frameUniformUploaded=true;}
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct InstancePackingKey(Matrix4x4 World,Vector4 BaseColor,float Metallic,float Roughness,
        float Filter,float Address,uint ObjectId,Vector2 LodMask,uint Grass);
    private sealed record InstancePackingSnapshot(InstancePackingKey[] Keys, byte[] Bytes)
    {
        // Shadow and development receipts can outlive both packing cache entries.
        internal bool Pinned;
        internal long ViewRevision;
        private Dictionary<uint, int>? rows;
        private bool indexed;

        internal void ResetRows() => indexed = false;

        internal bool TryGetRows(out Dictionary<uint, int> result)
        {
            if (indexed) { result = rows!; return true; }
            result = rows ??= new(Keys.Length);
            result.Clear();
            for (int i = 0; i < Keys.Length; i++)
                if (!result.TryAdd(Keys[i].ObjectId, i)) return false;
            indexed = true;
            return true;
        }
    }
    private readonly List<InstancePackingSnapshot> _instancePackingSnapshots=[];
    private readonly record struct RetainedInstancePacking(ForwardScene Scene, object Order, InstancePackingSnapshot Snapshot);
    private RetainedInstancePacking? _retainedInstancePacking;
    private byte[]? _uploadedInstancePayload;
    private sealed record TransformScratch(object Version, int[] Slots, NativeBuffer Buffer, byte[] Staging,
        ForwardMaterial[] Materials);
    private TransformScratch? _transformScratch;

    private PipelineInstanceSelection? TryMoveMainSelection(PipelineInstanceSelection previous, ForwardScene next, float[] displacement)
    {
        if (_legacyCpuPreparation || previous.HasLodCrossfade || HasAdditionalViews(next.Views) ||
            !SamePackingMaterials(previous.Scene.Materials, next.Materials) ||
            ConsecutiveRetainedDelta(previous.Scene, next) is not { } delta ||
            !ReferenceEquals(previous.Scene.RetainedVersion!.Layout, delta.Layout) ||
            !SameViewLayers(previous.Scene.Views, next.Views) ||
            !previous.Displacement.AsSpan().SequenceEqual(displacement) ||
            !PreparedRenderWorld.SameProjection(previous.Scene.Camera.ViewProjection, next.Camera.ViewProjection)) return null;

        // Retained patches include every user of a replaced mesh in RowChanges.
        // The visible sort key is (material, mesh, object), independent of the
        // later Three queue sort. Keep the selection flags exact as well.
        var casters = previous.BatchCasters;
        if (!delta.TransformsOnly)
            foreach (int index in delta.RowChanges)
            {
                var before = previous.Scene.Instances[index];
                var after = next.Instances[index];
                if (before.BatchInstance && (before.CastShadow || after.CastShadow)) casters = null;
                if (before.ObjectId != after.ObjectId || before.MaterialIndex != after.MaterialIndex ||
                    before.MeshIndex != after.MeshIndex || before.BatchInstance != after.BatchInstance ||
                    before.InstanceColor.HasValue != after.InstanceColor.HasValue ||
                    (before.InstanceAttributes is null) != (after.InstanceAttributes is null) ||
                    after.LodCrossfade is not null || after.RetainedGeometry is not null) return null;
            }

        var slots = previous.TransformSlots;
        if (slots is null)
        {
            slots = new int[next.Instances.Length];
            for (int i = 0; i < _pipelineInstances.Count; ++i)
                slots[delta.Layout.Objects[_pipelineInstances[i].ObjectId]] = i;
        }
        var selection = previous with { Scene = next, Order = new object(), TransformSlots = slots,
            BatchCasters = previous.HasBatch ? casters ?? new() : null };
        return _prepared.TryMoveInPlace(next, delta.RowChanges, slots, _pipelineInstances, displacement, MeshClipBounds)
            ? selection : null;
    }

    private RetainedInstancePacking? PreviousRetainedPacking(ForwardScene scene)
    {
        if (_retainedInstancePacking is not { } previous || !SamePackingMaterials(previous.Scene.Materials, scene.Materials)) return null;
        if (ReferenceEquals(previous.Scene.Instances, scene.Instances)) return previous;
        return ConsecutiveRetainedDelta(previous.Scene, scene) is { } delta &&
            ReferenceEquals(previous.Scene.RetainedVersion!.Layout, delta.Layout) ? previous : null;
    }

    private void RememberRetainedPacking(ForwardScene scene, object order, InstancePackingSnapshot snapshot)
        => _retainedInstancePacking = new(scene, order, snapshot);

    private static bool SameVisibleIds(List<ForwardInstance> previous, int count, PreparedRenderWorld next)
    {
        if (count != next.VisibleCount) return false;
        for (int i = 0; i < count; i++)
            if (previous[i].ObjectId != next.At(i).ObjectId) return false;
        return true;
    }

    private static bool SameVisibleOrder(List<ForwardInstance> previous, int count, PreparedRenderWorld next)
    {
        if (count != next.VisibleCount) return false;
        for (int i = 0; i < count; i++)
            if (!ReferenceEquals(previous[i], next.At(i))) return false;
        return true;
    }

    private static bool SamePackingMaterials(ForwardMaterial[] previous, ForwardMaterial[] next)
    {
        if (ReferenceEquals(previous, next)) return true;
        if (previous.Length != next.Length) return false;
        for (int i = 0; i < previous.Length; i++)
        {
            if (ReferenceEquals(previous[i], next[i])) continue;
            var a = (previous[i].BaseColorLinear, InstanceMaterialParameters(previous[i]));
            var b = (next[i].BaseColorLinear, InstanceMaterialParameters(next[i]));
            if (!MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref a, 1)).SequenceEqual(
                MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref b, 1)))) return false;
        }
        return true;
    }

    // Only evict the secondary entry. CPU command recording snapshots the data
    // on Write, but retained order, uploaded bytes and shadow comparisons may
    // still consult an older entry. Never recycle one referenced by those paths.
    private InstancePackingSnapshot? TakePackingStorage(int count)
    {
        if (_instancePackingSnapshots.Count != 2 || _legacyCpuPreparation) return null;
        var spare = _instancePackingSnapshots[1];
        if (spare.Pinned || spare.Keys.Length != count ||
            ReferenceEquals(spare, _retainedInstancePacking?.Snapshot) ||
            ReferenceEquals(spare.Bytes, _uploadedInstancePayload)) return null;
        _instancePackingSnapshots.RemoveAt(1);
        spare.ResetRows();
        spare.ViewRevision = checked(spare.ViewRevision + 1);
        return spare;
    }

    private InstancePackingKey[] ReorderRetainedPacking(ForwardScene scene, List<ForwardInstance> instances, Span<byte> bytes,
        RetainedInstancePacking previous, Dictionary<uint, int> previousRows, InstancePackingSnapshot? storage)
    {
        var keys = storage?.Keys ?? new InstancePackingKey[instances.Count];
        bool sameRows = ReferenceEquals(previous.Scene.Instances, scene.Instances);
        var layout = scene.RetainedVersion!.Layout;
        bytes.Clear();
        for (int i = 0; i < instances.Count; i++)
        {
            var instance = instances[i];
            var row = bytes.Slice(i * 160, 160);
            if ((sameRows || ReferenceEquals(previous.Scene.Instances[layout.Objects[instance.ObjectId]], instance)) &&
                previousRows.TryGetValue(instance.ObjectId, out int index))
            {
                // Camera selection may rearrange rows. Attribute offsets follow the current order.
                previous.Snapshot.Bytes.AsSpan(index * 160, 148).CopyTo(row);
                keys[i] = previous.Snapshot.Keys[index];
            }
            else
            {
                PackForwardInstance(scene, instance, row);
                keys[i] = InstanceKey(scene, instance);
                _cpuInstanceRowsPacked++;
            }
        }
        return keys;
    }
    private static InstancePackingKey InstanceKey(ForwardScene scene,ForwardInstance instance)
    {
        var material=scene.Materials[instance.MaterialIndex];
        return new(instance.World,InstanceFactor(material, instance),material.Metallic,material.Roughness,
            material.BaseTexture?.Sampler.FilterCode??0,material.BaseTexture?.Sampler.AddressCode??0,instance.ObjectId,instance.LodCrossfade?.DrawMask??Vector2.Zero,instance.GpuGrassWind?1u:0u);
    }
    private bool SameInstanceKey(ref InstancePackingKey key, ReadOnlySpan<InstancePackingKey> previous)
    {
        _cpuInstancePackingComparedBytes += Unsafe.SizeOf<InstancePackingKey>();
        return MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref key, 1))
            .SequenceEqual(MemoryMarshal.AsBytes(previous));
    }
    private InstancePackingSnapshot? ReuseInstancePacking(ForwardScene scene,List<ForwardInstance> instances)
    {
        if(_legacyCpuPreparation)return null;
        for(int slot=0;slot<_instancePackingSnapshots.Count;slot++)
        {
            var snapshot=_instancePackingSnapshots[slot];if(snapshot.Keys.Length!=instances.Count)continue;
            bool equal=true;
            bool watchRetainedCandidates = instances.Count >= 1024;
            int retainedCandidates = 0;
            for(int i=0;i<instances.Count;i++)
            {
                var instance = instances[i];
                var key=InstanceKey(scene,instance);
                if(!SameInstanceKey(ref key, snapshot.Keys.AsSpan(i, 1))){equal=false;break;}
                if (watchRetainedCandidates && instance.BatchInstance && instance.RetainedGeometry is null)
                    retainedCandidates++;
            }
            if(!equal)continue;
            if (retainedCandidates >= 1024) _cpuRetainedInstanceCandidateRows += retainedCandidates;
            if(slot!=0){_instancePackingSnapshots.RemoveAt(slot);_instancePackingSnapshots.Insert(0,snapshot);}
            _cpuInstancePackReuses++;return snapshot;
        }
        return null;
    }
    private InstancePackingSnapshot RememberInstancePacking(ForwardScene scene,List<ForwardInstance> instances,ReadOnlySpan<byte> bytes,
        InstancePackingKey[]? keys = null, InstancePackingSnapshot? storage = null)
    {
        if (keys is null)
        {
            keys = storage?.Keys ?? new InstancePackingKey[instances.Count];
            for (int i = 0; i < keys.Length; i++) keys[i] = InstanceKey(scene, instances[i]);
        }
        var snapshot = storage ?? new InstancePackingSnapshot(keys, bytes.ToArray());
        if (storage is not null) bytes.CopyTo(storage.Bytes);
        // Source original order and Post extraction order can differ. Keep at most those two private payloads;
        // arbitrary motion does not create an accumulating scene or frame cache.
        if(_instancePackingSnapshots.Count==2)_instancePackingSnapshots.RemoveAt(1);
        _instancePackingSnapshots.Insert(0,snapshot);return snapshot;
    }
    private void PinPackingPayload(byte[] source)
    {
        foreach (var entry in _instancePackingSnapshots)
            if (ReferenceEquals(source, entry.Bytes)) entry.Pinned = true;
    }

    private static Vector4 InstanceFactor(ForwardMaterial material, ForwardInstance instance)
        => instance.InstanceColor is { } color ? material.BaseColorLinear * new Vector4(color, 1) : material.BaseColorLinear;

    private static Vector4 InstanceMaterialParameters(ForwardMaterial material)
        => new(material.Metallic, material.Roughness, material.BaseTexture?.Sampler.FilterCode ?? 0,
            material.BaseTexture?.Sampler.AddressCode ?? 0);

    private (int Ranges, int Bytes) WriteChangedRows(NativeBuffer buffer, ReadOnlySpan<byte> previous, ReadOnlySpan<byte> next, int rowSize)
    {
        int ranges = 0, bytes = 0;
        for (int start = 0; start < next.Length;)
        {
            if (next.Slice(start, rowSize).SequenceEqual(previous.Slice(start, rowSize)))
            {
                start += rowSize;
                continue;
            }
            int end = start + rowSize;
            while (end < next.Length && !next.Slice(end, rowSize).SequenceEqual(previous.Slice(end, rowSize))) end += rowSize;
            Write(buffer, next.Slice(start, end - start), (ulong)start);
            ranges++;
            bytes += end - start;
            start = end;
        }
        return (ranges, bytes);
    }

    private void UploadInstances(byte[] bytes, bool partial = false)
    {
        if(!_legacyCpuPreparation&&_uploadedInstancePayload is {} previous&&
            (ReferenceEquals(bytes, previous) || bytes.AsSpan().SequenceEqual(previous)))
        {_cpuInstanceUploadReuses++;return;}
#if SHADER_DEVELOPMENT_WORKER
        if (_developmentDonor is not null && _developmentBorrowedBuffers.Contains(_instances))
        {
            var replacement = Buffer((ulong)_instanceBytes.Length, Silk.NET.Vulkan.BufferUsageFlags.VertexBufferBit);
            Free(_instances);
            _instances = replacement;
            _uploadedInstancePayload = null;
            _developmentReusedInstanceBuffers--;
        }
#endif
        if (partial && !_legacyCpuPreparation && _uploadedInstancePayload is { } current && current.Length == bytes.Length)
        {
            var uploaded = WriteChangedRows(_instances, current, bytes, 160);
            _cpuInstanceUploads += uploaded.Ranges;
            _cpuInstanceUploadBytes += uploaded.Bytes;
        }
        else { Write(_instances,bytes);_cpuInstanceUploads++;_cpuInstanceUploadBytes+=bytes.Length; }
        _uploadedInstancePayload=_legacyCpuPreparation?null:bytes;
    }
    private void ReleaseCpuPreparationData()
    {
        _appearanceRows.Dispose();
        _motionAppearanceHash?.Dispose();
        _motionAppearanceHash = null;
        _frameRows.Clear();
        _acceptedSharedPreparation = null;
        _pipelineInstanceSelection = null;
        _retainedInstancePacking = null;
        _transformScratch = null;
        _profilePreviousPreparationScene = null;
        _prepared.ClearSelection();
        _nextSharedCull?.ClearSelection();
        _renderViewCulling.ClearSelection();
        foreach(var mesh in _meshes.Values){_=mesh.Hash;mesh.SpareVertexBytes=null;mesh.OwnsVertexBytes=false;mesh.VertexBytes=[];mesh.IndexBytes=[];mesh.OwnedSource=null;}
        if (_shadowInstanceScratch.Length != 0)
        {
            BudgetHostStagingDelta(-_shadowInstanceScratch.Length);
            _shadowInstanceScratch = [];
        }
        _instancePackingSnapshots.Clear();_uploadedInstancePayload=null;_vertexReceipt=null;
    }
}
