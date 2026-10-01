using System.Numerics;

namespace Engine.Rendering.Vulkan;

/// <summary>Presentation-only immutable box input; raw coordinates use the existing Q32.32 unit.</summary>
public sealed record RenderBox(string Id, long XRaw, long YRaw, long ZRaw,
    long HalfXRaw, long HalfYRaw, long HalfZRaw, Vector4 Color);
public sealed record PerspectiveCamera(Vector3 Eye, Vector3 Target, Vector3 Up,
    float VerticalFovRadians, float Near, float Far)
{
    public static PerspectiveCamera Course { get; } = new(new(13,12,17),new(1,0,0),Vector3.UnitY,MathF.PI/4,0.1f,100f);
}
