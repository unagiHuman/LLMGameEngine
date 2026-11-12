using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Private copies only: the original validator still checks all scene, asset, instance,
    // camera, binding and UI contracts. This receipt covers only its derived vertex loop.
    private sealed record VertexInput(int MeshIndex, Matrix4x4 World, bool NoLod);
    private sealed record VertexReceipt(ForwardVertex[][] Meshes, Dictionary<uint, VertexInput> Instances,
        Matrix4x4 View, Matrix4x4 LightView, Vector3 Eye, bool Orthographic);
    private VertexReceipt? _vertexReceipt;
    private long _vertexReceiptReuses, _vertexReceiptScans;

    private static bool SameBits<T>(T a, T b) where T : unmanaged =>
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref a, 1)).SequenceEqual(
            MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref b, 1)));

    // input must be the renderer's isolated private copy, never an externally mutable frame.
    private void ValidateIsolatedVertices(ForwardFrameInput input)
    {
        var scene = input.Scene;
        var prior = _vertexReceipt;
        bool sameCamera = prior is not null && scene.Instances is { Length: <= 4096 } && scene.Camera is not null
            && SameBits(prior.View, scene.Camera.ViewProjection)
            && SameBits(prior.LightView, scene.Camera.LightViewProjection)
            && SameBits(prior.Eye, scene.Camera.Eye)
            && prior.Orthographic == scene.Camera.Orthographic;
        var meshMatches = new Dictionary<(int Current, int Previous), bool>();
        bool Reuse(ForwardInstance instance)
        {
            if (!sameCamera || prior is null || instance.LodCrossfade is not null
                || !prior.Instances.TryGetValue(instance.ObjectId, out var previous)
                || !previous.NoLod || !SameBits(previous.World, instance.World)
                || instance.MeshIndex < 0 || instance.MeshIndex >= scene.Meshes.Length
                || previous.MeshIndex < 0 || previous.MeshIndex >= prior.Meshes.Length)
            { _vertexReceiptScans++; return false; }
            var key = (instance.MeshIndex, previous.MeshIndex);
            if (!meshMatches.TryGetValue(key, out bool same))
            {
                var mesh = scene.Meshes[instance.MeshIndex];
                same = mesh is not null && mesh.Vertices is not null &&
                    MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()).SequenceEqual(
                        MemoryMarshal.AsBytes(prior.Meshes[previous.MeshIndex].AsSpan()));
                meshMatches.Add(key, same);
            }
            if (same) _vertexReceiptReuses++; else _vertexReceiptScans++;
            return same;
        }
        // Failed input cannot replace the prior receipt; all non-vertex checks always run.
        _ = ForwardFrameValidation.ValidateOwned(input, Reuse);
        const long maxCachedVertexBytes = 16L * 1024 * 1024;
        const int maxCachedInstances = 4096;
        // This bounds only optional receipt memory; larger valid scenes still take the exact
        // validator on every frame and keep their original DeviceBudget and capacity.
        if (scene.Instances.Length > maxCachedInstances) { _vertexReceipt = null; return; }
        long bytes = 0;
        foreach (var mesh in scene.Meshes)
        {
            bytes += (long)mesh.Vertices.Length * sizeof(ForwardVertex);
            if (bytes > maxCachedVertexBytes) { _vertexReceipt = null; return; }
        }
        _vertexReceipt = new(scene.Meshes.Select(m => m.Vertices).ToArray(),
            scene.Instances.ToDictionary(i => i.ObjectId,
                i => new VertexInput(i.MeshIndex, i.World, i.LodCrossfade is null)),
            scene.Camera!.ViewProjection, scene.Camera.LightViewProjection, scene.Camera.Eye, scene.Camera.Orthographic);
    }
}
