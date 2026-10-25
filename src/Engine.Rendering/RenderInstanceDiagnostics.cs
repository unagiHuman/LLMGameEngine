using System.Numerics;
namespace Engine.Rendering;

internal static class RenderInstanceDiagnostics
{
    internal static string? TransformReason(Matrix4x4 world) => TransformReason(world, out _);
    internal static string? TransformReason(Matrix4x4 world, out Matrix4x4 inverse)
    {
        inverse = default;
        if (!RenderMath.Finite(world)) return "non-finite transform";
        if (!Matrix4x4.Invert(world, out inverse)) return "non-invertible transform";
        if (!RenderMath.Finite(inverse)) return "non-finite inverse transform";
        return null;
    }
}
