using Engine.Rendering;
using System.Runtime.CompilerServices;

namespace Engine.Rendering.Vulkan;

/// <summary>Owned target quality for regular indexed generated surfaces. Both domain ends,
/// local bounds and the 32-byte vertex ABI remain unchanged. This static quality level does
/// not change topology at runtime or remove any authored deformation expression.</summary>
internal static class OceanGeometryGridLod
{
    private sealed record BufferGrid((int Width, int Height) Source, (int Width, int Height) Effective);
    private static readonly ConditionalWeakTable<RenderStorageBuffer, BufferGrid> Buffers = new();
    internal static int ResolveAxis(int vertices, int level)
        => checked(Math.Max(1, (vertices - 1) / (1 << level)) + 1);

    internal static OceanGridDefinition ResolveGrid(OceanGridDefinition grid)
    {
        // Reject an invalid original instead of making it appear valid through reduction.
        grid.Validate();
        if (grid.OwnedLodShape is { } shape && shape == (grid.Width, grid.Height)) return grid;
        int level = RenderBuildConfiguration.GeometryGridDownsampleLevel;
        if (level == 0) return grid;
        int width = ResolveAxis(grid.Width, level), height = ResolveAxis(grid.Height, level);
        var resolved = grid with { Width = width, Height = height, OwnedLodShape = (width, height), OwnedLodSourceShape = (grid.Width, grid.Height) };
        resolved.Validate();
        return resolved;
    }

    internal static void RegisterBuffer(RenderStorageBuffer vertices, OceanGridDefinition grid)
    {
        if (grid.OwnedLodSourceShape is { } source && grid.OwnedLodShape is { } effective && effective == (grid.Width, grid.Height))
            Buffers.Add(vertices, new(source, effective));
    }

    internal static (int Width, int Height) ResolveMotionShape(RenderStorageBuffer vertices, int width, int height)
    {
        // A caller can already use the composition's effective dimensions. Otherwise only
        // this helper's actual target-owned producer may remap exact original dimensions.
        // An arbitrary lower-resolution buffer cannot weaken the existing layout contract.
        if (vertices.Extent == new RenderBufferExtent(checked(width * 2), height)) return (width, height);
        return Buffers.TryGetValue(vertices, out var grid) && grid.Source == (width, height)
            && vertices.Extent == new RenderBufferExtent(grid.Effective.Width * 2, grid.Effective.Height)
            ? grid.Effective : (width, height);
    }
}
