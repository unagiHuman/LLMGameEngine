using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private enum MeshMemoryPlacement { HostMapped, DeviceLocalMapped, DeviceLocalStaged }

    // Test switches exercise the fallback and the transfer path on the same device.
    private readonly string? _testMeshMemory = Environment.GetEnvironmentVariable("ENGINE_TEST_FORWARD_MESH_MEMORY");

    private bool RequiresMutableMesh(ForwardMesh mesh) =>
        mesh.FixedTopologyMotion || mesh.UsesGpuDeformation || _geometryStreams.ContainsKey(mesh.Id);

    private bool MeshStorageMustChange(ForwardMesh mesh, MeshTarget target) =>
        !target.MutableGeometry && RequiresMutableMesh(mesh);

    private MeshTarget CreateMeshTarget(ForwardMesh mesh, string hash, byte[] vertices, byte[] indices,
        bool mutable, bool reload = false)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var trialTiming = FirstFrameStage(DevelopmentFirstFrameTiming.Stage.MeshUpload);
#endif
        var target = new MeshTarget
        {
            Hash = hash,
            IndexCount = (uint)mesh.Indices.Length,
            VertexBytes = _legacyCpuPreparation ? [] : vertices,
            IndexBytes = _legacyCpuPreparation ? [] : indices,
            TangentBytes = MemoryMarshal.AsBytes(mesh.TangentData).ToArray(),
            VertexStreams = mesh.HasVertexStreams ? mesh : null,
            ClipBounds = reload ? null : ForwardClipBounds.Capture(mesh.Vertices),
            MutableGeometry = mutable
        };
        if (!mutable && _testMeshMemory != "host" && _recordingGpuFrame is null)
        {
            if (_testMeshMemory != "staging" && TryAllocateLocalMesh(target, vertices, indices, MeshMemoryPlacement.DeviceLocalMapped, reload))
                return target;
            if (TryAllocateLocalMesh(target, vertices, indices, MeshMemoryPlacement.DeviceLocalStaged, reload))
                return target;
        }
        AllocateMeshBuffers(target, vertices, indices, MeshMemoryPlacement.HostMapped, reload);
        return target;
    }

    private bool TryAllocateLocalMesh(MeshTarget target, byte[] vertices, byte[] indices,
        MeshMemoryPlacement placement, bool reload)
    {
        try
        {
            AllocateMeshBuffers(target, vertices, indices, placement, reload);
            return true;
        }
        catch (RenderContractException error) when (!_poisoned &&
            (ShadowOptionalAllocationUnavailable(error) || error.Code is "FORWARD_MESH_LOCAL_MEMORY_TYPE" or "RELOAD_PIPELINE_CREATE:MapWrite:ErrorMemoryMapFailed"))
        {
            return false;
        }
    }

    private void AllocateMeshBuffers(MeshTarget target, byte[] vertices, byte[] indices,
        MeshMemoryPlacement placement, bool reload)
    {
        var role = placement switch
        {
            MeshMemoryPlacement.DeviceLocalMapped => BufferMemoryRole.DirectMeshUpload,
            MeshMemoryPlacement.DeviceLocalStaged => BufferMemoryRole.StagedMeshTarget,
            _ => BufferMemoryRole.CpuMapped
        };
        bool recoverable = reload || placement != MeshMemoryPlacement.HostMapped;
        NativeBuffer? vertexBuffer = null, indexBuffer = null, tangentBuffer = null;
        try
        {
            vertexBuffer = Buffer((ulong)vertices.Length, BufferUsageFlags.VertexBufferBit, role, recoverable);
            if (reload && Environment.GetEnvironmentVariable("ENGINE_TEST_FORWARD_MESH_RELOAD_ALLOCATION_FAILURE") == "1")
                throw new RenderContractException("FORWARD_MESH_RELOAD_TEST_ALLOCATION");
            indexBuffer = Buffer((ulong)indices.Length, BufferUsageFlags.IndexBufferBit, role, recoverable);
            if (target.TangentBytes.Length != 0)
                tangentBuffer = Buffer((ulong)target.TangentBytes.Length, BufferUsageFlags.VertexBufferBit, role, recoverable);

            if (placement == MeshMemoryPlacement.DeviceLocalStaged)
                StageMeshBuffers(vertexBuffer, vertices, indexBuffer, indices, tangentBuffer, target.TangentBytes);
            else
            {
                WriteMeshBuffer(vertexBuffer, vertices, recoverable);
                WriteMeshBuffer(indexBuffer, indices, recoverable);
                if (tangentBuffer is not null) WriteMeshBuffer(tangentBuffer, target.TangentBytes, recoverable);
            }

            target.Vertices = vertexBuffer;
            target.Indices = indexBuffer;
            target.Tangents = tangentBuffer;
            target.Placement = placement;
        }
        catch
        {
            if (!_poisoned)
            {
                if (vertexBuffer is not null) Free(vertexBuffer);
                if (indexBuffer is not null) Free(indexBuffer);
                if (tangentBuffer is not null) Free(tangentBuffer);
            }
            throw;
        }
    }

    private void WriteMeshBuffer(NativeBuffer buffer, ReadOnlySpan<byte> bytes, bool recoverable)
    {
        if (!recoverable || _recordingGpuFrame is not null)
        {
            Write(buffer, bytes);
            return;
        }
        _directWriteCalls++;
        _directWriteBytes += bytes.Length;
        WriteImmediate(buffer, bytes, recoverable: true);
    }

    private void StageMeshBuffers(NativeBuffer vertices, byte[] vertexBytes, NativeBuffer indices, byte[] indexBytes,
        NativeBuffer? tangents, byte[] tangentBytes)
    {
        // Mesh preparation has already completed the previous frame. The upload uses its idle
        // command buffer and fence and leaves the frame submission and retirement ledger untouched.
        var staging = Buffer(vertices.Bytes + indices.Bytes + (tangents?.Bytes ?? 0),
            BufferUsageFlags.TransferSrcBit, recoverable: true);
        try
        {
            WriteImmediate(staging, vertexBytes, recoverable: true);
            WriteImmediate(staging, indexBytes, vertices.Bytes, recoverable: true);
            if (tangents is not null) WriteImmediate(staging, tangentBytes, vertices.Bytes + indices.Bytes, recoverable: true);

            BeginFrameCommand(_command);
            Copy(vertices, 0);
            Copy(indices, vertices.Bytes);
            if (tangents is not null) Copy(tangents, vertices.Bytes + indices.Bytes);
            var barrier = new MemoryBarrier
            {
                SType = StructureType.MemoryBarrier,
                SrcAccessMask = AccessFlags.TransferWriteBit,
                DstAccessMask = AccessFlags.VertexAttributeReadBit | AccessFlags.IndexReadBit
            };
            _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.VertexInputBit,
                0, 1, in barrier, 0, null, 0, null);
            Check(_vk.EndCommandBuffer(_command), "EndMeshUpload");
            Fence fence = _fence;
            Check(_vk.ResetFences(_device, 1, in fence), "ResetMeshUploadFence");
            CommandBuffer command = _command;
            var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &command };
#if SHADER_DEVELOPMENT_WORKER
            using (FirstFrameStage(DevelopmentFirstFrameTiming.Stage.QueueSubmit))
#endif
                Check(_vk.QueueSubmit(_queue, 1, in submit, fence), "SubmitMeshUpload");
#if SHADER_DEVELOPMENT_WORKER
            using (FirstFrameStage(DevelopmentFirstFrameTiming.Stage.FenceWait))
#endif
                Check(_vk.WaitForFences(_device, 1, in fence, true, 10_000_000_000), "WaitMeshUploadFence");
        }
        finally { if (!_poisoned) Free(staging); }

        void Copy(NativeBuffer target, ulong offset)
        {
            var copy = new BufferCopy(offset, 0, target.Bytes);
            _vk.CmdCopyBuffer(_command, staging.Handle, target.Handle, 1, in copy);
        }
    }
}
