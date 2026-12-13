using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _profileDeviceLocalShadowGeometry = GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_SHADOW_LOCAL_GEOMETRY") == "1";

    private sealed record LocalShadowMesh(string MeshHash, NativeBuffer? Vertices, NativeBuffer? Indices);

    private LocalShadowMesh? GetLocalShadowGeometry(ForwardMesh source, MeshTarget mesh)
    {
        if (mesh.Placement != MeshMemoryPlacement.HostMapped || mesh.MutableGeometry || RequiresMutableMesh(source) ||
            mesh.VertexBytes.Length == 0) return null;
        var previous = mesh.LocalShadowGeometry;
        if (previous?.MeshHash == mesh.Hash) return previous;

        NativeBuffer? vertices = null, indices = null;
        try
        {
            _vk.GetPhysicalDeviceMemoryProperties(_physical, out var properties);
            if (IsDeviceLocal(mesh.Vertices, properties) && IsDeviceLocal(mesh.Indices, properties))
                return null;
            vertices = TryLocalShadowBuffer(mesh.Vertices, mesh.VertexBytes, BufferUsageFlags.VertexBufferBit, properties);
            indices = TryLocalShadowBuffer(mesh.Indices, mesh.IndexBytes, BufferUsageFlags.IndexBufferBit, properties);
            if (previous is not null) FreeLocalShadowGeometry(previous);
            return mesh.LocalShadowGeometry = new(mesh.Hash, vertices, indices);
        }
        catch
        {
            if (!_poisoned)
            {
                if (vertices is not null) Free(vertices);
                if (indices is not null) Free(indices);
            }
            throw;
        }
    }

    private static bool IsDeviceLocal(NativeBuffer buffer, PhysicalDeviceMemoryProperties properties) =>
        (properties.MemoryTypes[(int)buffer.MemoryTypeIndex].PropertyFlags & MemoryPropertyFlags.DeviceLocalBit) != 0;

    private NativeBuffer? TryLocalShadowBuffer(NativeBuffer original, byte[] bytes, BufferUsageFlags usage, PhysicalDeviceMemoryProperties properties)
    {
        if (IsDeviceLocal(original, properties))
            return null;
        if (FindMemoryType(uint.MaxValue, MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit | MemoryPropertyFlags.DeviceLocalBit) is null)
            return null;
        NativeBuffer candidate;
        try { candidate = Buffer((ulong)bytes.Length, usage, BufferMemoryRole.PreferLocalMapped, recoverable: true); }
        catch (RenderContractException error) when (ShadowOptionalAllocationUnavailable(error)) { return null; }
        try
        {
            if (!IsDeviceLocal(candidate, properties))
            {
                Free(candidate);
                return null;
            }
            Write(candidate, bytes);
            return candidate;
        }
        catch
        {
            if (!_poisoned) Free(candidate);
            throw;
        }
    }

    private void FreeLocalShadowGeometry(LocalShadowMesh local)
    {
        if (local.Vertices is { } vertices) Free(vertices);
        if (local.Indices is { } indices) Free(indices);
    }
}
