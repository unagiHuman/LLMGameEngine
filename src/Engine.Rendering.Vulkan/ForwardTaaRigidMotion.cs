using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed record RigidMotionFrame(ForwardScene Scene, RenderMotionFrame Frame, MotionSources Sources,
        long DevelopmentEpoch, int[] SceneRowByObjectOrder, int[] ObjectOrderBySceneRow, int[]? Changes);

    private sealed record RigidMotionUpload(RigidMotionFrame Current, RenderMotionTable Table,
        int[]? SceneRows, float[] Values);

    private RigidMotionFrame? _completedRigidMotion, _uploadedRigidMotion;
    private RigidMotionFrame? TemporalRigidMotion => _scheduledTemporalValid ? _scheduledRigidMotion : _completedRigidMotion;
    private bool[]? _stagedRigidValidity;
    private int _stagedRigidMatchedObjects;

    private RigidMotionFrame? PrepareRigidMotionFrame(ForwardFrameInput input, RenderSceneFrame.RenderInput? owned)
    {
        if (!UsesForwardTaa || _fullFrameValidation || owned?.BorrowsSnapshot != true ||
            _recordingGpuFrame is { Local: false } ||
            _usesPreviousViewRay || HasGeneratedGeometry || _gpuSkins.Count != 0 ||
            Array.Exists(input.Scene.Meshes, mesh => mesh.FixedTopologyMotion || mesh.UsesGpuDeformation)) return null;

        var scene = input.Scene;
        var previous = TemporalRigidMotion;
        var changes = previous is null ? null : RigidMotionChanges(previous.Scene, scene);
        var sources = previous is not null && previous.DevelopmentEpoch == _developmentEpoch &&
            ReferenceEquals(previous.Scene.Meshes, scene.Meshes) && ReferenceEquals(previous.Scene.Materials, scene.Materials)
            ? previous.Sources : CaptureMotionSources(input);
        var frame = RenderMotionFrame.BorrowRigid(input, sources.DefaultVertex, sources.Meshes, sources.Vertices);
        if (changes is not null)
            return new(scene, frame, sources, _developmentEpoch, previous!.SceneRowByObjectOrder, previous.ObjectOrderBySceneRow, changes);

        var order = ObjectOrder(scene);
        static int[] ObjectOrder(ForwardScene source) => Enumerable.Range(0, source.Instances.Length)
            .OrderBy(row => source.Instances[row].ObjectId).ToArray();
        var inverse = new int[order.Length];
        for (int i = 0; i < order.Length; i++) inverse[order[i]] = i;
        return new(scene, frame, sources, _developmentEpoch, order, inverse, null);
    }

    private static int[]? RigidMotionChanges(ForwardScene previous, ForwardScene current)
    {
        if (ConsecutiveRetainedDelta(previous, current) is { } delta)
            return delta.RowChanges.Length == delta.RowStorage.Length ? delta.RowStorage : delta.RowChanges.ToArray();
        if (ReferenceEquals(previous.Instances, current.Instances)) return [];

        // Describe inputs lack a contiguous journal. Check correspondence before
        // using the previous order. Ref-equal immutable rows need no value comparison.
        if (previous.Instances.Length != current.Instances.Length) return null;
        List<int>? changes = null;
        for (int i = 0; i < current.Instances.Length; i++)
        {
            var before = previous.Instances[i];
            var after = current.Instances[i];
            if (ReferenceEquals(before, after)) continue;
            if (before.ObjectId != after.ObjectId) return null;
            if (!PreparedRenderWorld.SameProjection(before.World, after.World) || before.SourceEntityId != after.SourceEntityId ||
                before.MotionIdentity != after.MotionIdentity || before.MeshIndex != after.MeshIndex ||
                before.MaterialIndex != after.MaterialIndex || (before.LodCrossfade is null) != (after.LodCrossfade is null))
                (changes ??= []).Add(i);
        }
        return changes?.ToArray() ?? [];
    }

    private static RetainedSceneVersion? ConsecutiveRetainedDelta(ForwardScene previous, ForwardScene current)
        => current.RetainedVersion is { Previous: not null } delta &&
            ReferenceEquals(delta.Previous, previous.RetainedVersion?.Identity) && ReferenceEquals(delta.LayoutRows, current.Instances)
            ? delta : null;

    private RigidMotionUpload? PrepareRigidMotionUpload(RigidMotionFrame? current, bool allowPrevious)
    {
        if (current?.Changes is not { } changes || TemporalRigidMotion is not { } previous ||
            !ReferenceEquals(previous.Frame, TemporalMotionPrevious)) return null;
        var table = RenderMotionTable.CreateRigidHeader(current.Frame, previous.Frame, (int)_renderWidth,
            (int)_renderHeight, allowPrevious, current.SceneRowByObjectOrder.Length);
        if (!table.Valid) return null;

        bool reuse = ReferenceEquals(_uploadedRigidMotion, previous) &&
            (!RecordingLocalFrame || _stagedRigidValidity is not null) &&
            (ReferenceEquals(current.Sources, previous.Sources) ||
                SameHashes(current.Sources.Vertices, previous.Sources.Vertices) &&
                (ConsecutiveRetainedDelta(previous.Scene, current.Scene) is not null ||
                    SameHashes(current.Sources.Meshes, previous.Sources.Meshes)));
        // Rows that moved last frame must return to their stationary transform when they stop.
        int[]? rows = reuse ? changes.Length == 0 ? previous.Changes ?? [] :
            previous.Changes is not { Length: > 0 } oldChanges ? changes : changes.Union(oldChanges).ToArray() : null;
        int count = rows?.Length ?? table.ObjectCount;
        var values = count == 0 ? [] : new float[checked(count * RenderMotionTable.ObjectFloatCount)];
        int matched = reuse ? (RecordingLocalFrame ? _stagedRigidMatchedObjects : _motionObservation!.MatchedObjects) : 0;
        for (int i = 0; i < count; i++)
        {
            int row = rows is null ? current.SceneRowByObjectOrder[i] : rows[i];
            var after = current.Scene.Instances[row];
            var before = previous.Scene.Instances[row];
            var data = values.AsSpan(i * RenderMotionTable.ObjectFloatCount, RenderMotionTable.ObjectFloatCount);
            data[0] = BitConverter.UInt32BitsToSingle(after.ObjectId);
            if (Matches(current, after, previous, before) && RenderMotionTable.WriteRigidTransform(data, after.World, before.World, out _))
                matched++;
        }
        table.RigidMatchedObjects = matched;
        return new(current, table, rows, values);

        static bool Matches(RigidMotionFrame a, ForwardInstance after, RigidMotionFrame b, ForwardInstance before)
            => after.LodCrossfade is null && before.LodCrossfade is null && after.SourceEntityId == before.SourceEntityId &&
                after.MotionIdentity == before.MotionIdentity &&
                a.Sources.Meshes[a.Scene.Meshes[after.MeshIndex].Id] == b.Sources.Meshes[b.Scene.Meshes[before.MeshIndex].Id] &&
                a.Sources.Vertices[a.Scene.Materials[after.MaterialIndex].Id] == b.Sources.Vertices[b.Scene.Materials[before.MaterialIndex].Id];
        static bool SameHashes(Dictionary<string, string> a, Dictionary<string, string> b)
            => a.Count == b.Count && a.All(item => b.TryGetValue(item.Key, out var hash) && item.Value == hash);
    }

    private void WriteRigidMotion(RigidMotionUpload upload)
    {
        _uploadedRigidMotion = null;
        int headerBytes = RenderMotionTable.HeaderFloatCount * sizeof(float);
        int rowBytes = RenderMotionTable.ObjectFloatCount * sizeof(float);
        var buffer = MotionBuffer(checked(headerBytes + upload.Table.ObjectCount * rowBytes));
        if (RecordingLocalFrame)
        {
            // The shared motion table is updated by ordered GPU copies. Track sparse
            // validity on the CPU, since mapped bytes may still belong to an older draw.
            Write(buffer, MemoryMarshal.AsBytes(upload.Table.Data));
            if (upload.SceneRows is { } stagedRows)
            {
                var validity = _stagedRigidValidity!;
                for (int i = 0; i < stagedRows.Length; i++)
                {
                    int row = upload.Current.ObjectOrderBySceneRow[stagedRows[i]];
                    var values = upload.Values.AsSpan(i * RenderMotionTable.ObjectFloatCount, RenderMotionTable.ObjectFloatCount);
                    if (validity[row]) upload.Table.RigidMatchedObjects--;
                    validity[row] = values[1] == 1;
                    Write(buffer, MemoryMarshal.AsBytes(values), (ulong)(headerBytes + row * rowBytes));
                }
            }
            else
            {
                Write(buffer, MemoryMarshal.AsBytes(upload.Values.AsSpan()), (ulong)headerBytes);
                if (_stagedRigidValidity?.Length != upload.Table.ObjectCount)
                    _stagedRigidValidity = new bool[upload.Table.ObjectCount];
                for (int i = 0; i < _stagedRigidValidity.Length; i++)
                    _stagedRigidValidity[i] = upload.Values[i * RenderMotionTable.ObjectFloatCount + 1] == 1;
            }
            _stagedRigidMatchedObjects = upload.Table.MatchedObjects;
        }
        else if (upload.SceneRows is not { Length: > 0 } rows)
        {
            Write(buffer, MemoryMarshal.AsBytes(upload.Table.Data));
            if (upload.SceneRows is null) Write(buffer, MemoryMarshal.AsBytes(upload.Values.AsSpan()), (ulong)headerBytes);
        }
        else
        {
            // A single map for sparse writes, with each validity bit stored beside its transform.
            void* mapped = null;
            Check(_vk.MapMemory(_device, buffer.Memory, 0, buffer.Bytes, 0, ref mapped), "MapWrite");
            try
            {
                upload.Table.Data.CopyTo(new Span<float>(mapped, RenderMotionTable.HeaderFloatCount));
                for (int i = 0; i < rows.Length; i++)
                {
                    int offset = headerBytes + upload.Current.ObjectOrderBySceneRow[rows[i]] * rowBytes;
                    var target = new Span<float>((byte*)mapped + offset, RenderMotionTable.ObjectFloatCount);
                    upload.Table.RigidMatchedObjects -= target[1] == 1 ? 1 : 0;
                    upload.Values.AsSpan(i * RenderMotionTable.ObjectFloatCount, RenderMotionTable.ObjectFloatCount).CopyTo(target);
                }
                _directWriteCalls++;
                _directWriteBytes += headerBytes + (long)rows.Length * rowBytes;
            }
            finally { _vk.UnmapMemory(_device, buffer.Memory); }
        }
        if (!RecordingLocalFrame) _stagedRigidValidity = null;
        _uploadedRigidMotion = upload.Current;
    }
}
